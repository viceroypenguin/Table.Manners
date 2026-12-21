import { Check, FileSearch, KeyRound, LoaderCircle, Pencil, Plus, Trash2, X } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import type { KeyboardEvent, ReactNode } from 'react';
import { errorMessage } from './api';
import type { Cell, Column } from './api';
import './grid-editing.css';

interface GridEditing {
  columnNames: (string | null)[];
  keyOrdinals: number[];
  onUpdate: (key: Record<string, Cell>, values: Record<string, Cell>) => Promise<void>;
  onAdd?: (values: Record<string, Cell>) => Promise<void>;
  onDelete?: (key: Record<string, Cell>) => Promise<void>;
}

interface GridProps {
  label: string;
  columns: string[];
  rows: Cell[][];
  metadata?: Column[];
  offset?: number;
  editing?: GridEditing;
}

type Selection =
  | { kind: 'add'; focus: number }
  | { kind: 'update' | 'delete'; key: Record<string, Cell>; token: string; focus: number };

function CellValue({ value }: { value: Cell | undefined }) {
  if (value == null) return <span className="null-value">NULL</span>;
  const text = String(value);
  return <span className={typeof value === 'number' || typeof value === 'boolean' ? 'literal-value' : undefined} title={text}>{text}</span>;
}

function rowKey(editing: GridEditing | undefined, row: Cell[]): Record<string, Cell> | undefined {
  if (!editing?.keyOrdinals.length) return undefined;
  const entries: [string, Cell][] = [];
  for (const index of editing.keyOrdinals) {
    const name = editing.columnNames[index];
    const value = row[index];
    if (name == null || value == null) return undefined;
    entries.push([name, value]);
  }
  return Object.fromEntries(entries);
}

export function Grid({ label, columns, rows, metadata, offset = 0, editing }: GridProps) {
  const [selection, setSelection] = useState<Selection>();
  const [draft, setDraft] = useState<Map<number, Cell>>(new Map());
  const [error, setError] = useState<string>();
  const [pending, setPending] = useState(false);
  const saving = useRef(false);
  const activeField = useRef<HTMLInputElement | HTMLSelectElement>(null);
  const definitions = new Map(metadata?.map(column => [column.name, column]));
  const keyColumns = new Set(editing?.keyOrdinals);
  function columnAt(index: number) {
    const name = editing ? editing.columnNames[index] : columns[index];
    return name == null ? undefined : definitions.get(name);
  }
  const canEdit = (index: number, adding: boolean) =>
    editing?.columnNames[index] != null && !columnAt(index)?.generated
    && (adding || (!keyColumns.has(index) && !columnAt(index)?.primaryKey));
  const firstEditable = columns.findIndex((_, index) => canEdit(index, false));
  const firstInsertable = columns.findIndex((_, index) => canEdit(index, true));
  const hasActions = editing != null && (editing.onAdd != null
    || (keyColumns.size > 0 && (firstEditable >= 0 || editing.onDelete != null)));

  useEffect(() => { activeField.current?.focus(); }, [selection]);

  function begin(next: Selection) {
    setDraft(new Map());
    setError(undefined);
    setSelection(next);
  }

  function cancel() {
    setSelection(undefined);
    setError(undefined);
  }

  function change(index: number, value: Cell) {
    setDraft(previous => new Map(previous).set(index, value));
  }

  async function save() {
    if (!editing || !selection || saving.current) return;
    const values = Object.fromEntries(
      [...draft].map(([index, value]) => [editing.columnNames[index]!, value]),
    );
    if (selection.kind === 'update' && draft.size === 0) {
      cancel();
      return;
    }

    saving.current = true;
    setPending(true);
    setError(undefined);
    try {
      if (selection.kind === 'add') await editing.onAdd?.(values);
      else if (selection.kind === 'delete') await editing.onDelete?.(selection.key);
      else await editing.onUpdate(selection.key, values);
      cancel();
    } catch (cause) {
      setError(errorMessage(cause));
    } finally {
      saving.current = false;
      setPending(false);
    }
  }

  function handleFieldKey(event: KeyboardEvent) {
    if (event.nativeEvent.isComposing || pending) return;
    if (event.key === 'Escape') {
      event.preventDefault();
      cancel();
    } else if (event.key === 'Enter') {
      event.preventDefault();
      void save();
    }
  }

  function field(index: number, original: Cell | undefined) {
    const value = draft.has(index) ? draft.get(index) : original;
    const column = columnAt(index);
    const type = column?.dataType.toLowerCase().split('(')[0].trim();
    const isBoolean = type != null && ['bit', 'bool', 'boolean'].includes(type);
    const nonNullValue = isBoolean ? false : '';
    const caption = columns[index] || column?.name || 'Value';
    const ref = (element: HTMLInputElement | HTMLSelectElement | null) => {
      if (selection?.focus === index) activeField.current = element;
    };
    return <div className="inline-field">
      {isBoolean ? (
        <select aria-label={caption} disabled={pending} onKeyDown={handleFieldKey} ref={ref}
          value={value == null ? '' : ['1', 'true'].includes(String(value).toLowerCase()) ? 'true' : 'false'}
          onChange={event => change(index, event.target.value === 'true')}>
          <option value="" disabled>{value === null ? 'NULL' : 'Default'}</option>
          <option value="true">True</option>
          <option value="false">False</option>
        </select>
      ) : (
        <input aria-label={caption} disabled={pending} onKeyDown={handleFieldKey} ref={ref}
          value={value == null ? '' : String(value)}
          placeholder={value === null ? 'NULL' : value === undefined ? 'Default' : undefined}
          onChange={event => change(index, event.target.value)} />
      )}
      {column?.nullable && <button type="button" className="inline-null" aria-pressed={value === null}
        disabled={pending} title={`Set ${caption} to NULL`} onClick={() => change(index, value === null ? nonNullValue : null)}>NULL</button>}
    </div>;
  }

  function selectionControls() {
    const deleting = selection?.kind === 'delete';
    return <>
      {deleting && <span className="inline-delete-label">Delete?</span>}
      <button type="button" className="cell-button inline-apply" disabled={pending} onClick={() => void save()}
        aria-label={deleting ? 'Confirm delete' : 'Save row'} title={deleting ? 'Confirm delete' : 'Save row'}>
        {pending ? <LoaderCircle size={16} className="spin" /> : <Check size={16} />}
      </button>
      <button type="button" className="cell-button" disabled={pending} onClick={cancel} aria-label="Cancel row change" title="Cancel">
        <X size={16} />
      </button>
    </>;
  }

  return (
    <>
      {error && <p className="inline-grid-error" role="alert">{error}</p>}
      <div className="grid-scroll" tabIndex={0} aria-label={label}>
        <table className="data-grid" aria-label={label}>
          <thead><tr>
            <th scope="col" className="row-index">#</th>
            {columns.map((name, index) => {
              const column = columnAt(index);
              return <th key={index} scope="col">
                <span className="column-label">{name || '(unnamed)'}{(keyColumns.has(index) || column?.primaryKey) && <KeyRound size={12} aria-label="Primary key" />}</span>
                {column && <span className="column-type">{column.dataType}</span>}
              </th>;
            })}
            {hasActions && <th scope="col" className="row-actions">
              {editing?.onAdd && <button type="button" className="cell-button" disabled={selection != null}
                aria-label="Add row" title="Add row" onClick={() => begin({ kind: 'add', focus: firstInsertable })}><Plus size={16} /></button>}
              {!editing?.onAdd && <span className="sr-only">Actions</span>}
            </th>}
          </tr></thead>
          <tbody>
            {selection?.kind === 'add' && <tr className="inline-row-active">
              <td className="row-index">New</td>
              {columns.map((_, index) => <td key={index}>{canEdit(index, true) ? field(index, undefined) : <span className="null-value">Default</span>}</td>)}
              <td className="row-actions">{selectionControls()}</td>
            </tr>}
            {rows.map((row, index) => {
              const key = rowKey(editing, row);
              const token = key ? JSON.stringify(key) : `row-${index}`;
              const selected = selection?.kind !== 'add' && selection?.token === token;
              const updating = selected && selection.kind === 'update';
              const number = offset + index + 1;
              return <tr key={token} className={selected ? 'inline-row-active' : undefined}>
                <td className="row-index">{number}</td>
                {columns.map((_, columnIndex) => <td key={columnIndex} onDoubleClick={
                  key && !selection && canEdit(columnIndex, false)
                    ? () => begin({ kind: 'update', key, token, focus: columnIndex })
                    : undefined
                } className={key && canEdit(columnIndex, false) ? 'inline-editable-cell' : undefined}>
                  {updating && canEdit(columnIndex, false) ? field(columnIndex, row[columnIndex])
                    : <CellValue value={row[columnIndex]} />}
                </td>)}
                {hasActions && <td className="row-actions">
                  {selected ? selectionControls() : key && <>
                    {firstEditable >= 0 && <button type="button" className="cell-button" disabled={selection != null}
                      aria-label={`Edit row ${number}`} title="Edit row" onClick={() => begin({ kind: 'update', key, token, focus: firstEditable })}><Pencil size={15} /></button>}
                    {editing?.onDelete && <button type="button" className="cell-button cell-delete" disabled={selection != null}
                      aria-label={`Delete row ${number}`} title="Delete row" onClick={() => begin({ kind: 'delete', key, token, focus: -1 })}><Trash2 size={15} /></button>}
                  </>}
                </td>}
              </tr>;
            })}
          </tbody>
        </table>
      </div>
    </>
  );
}

export function Placeholder({ loading, title, children }: { loading?: boolean; title: string; children?: ReactNode }) {
  const Icon = loading ? LoaderCircle : FileSearch;
  return <div className="placeholder" role={loading ? 'status' : undefined}>
    <span className="placeholder-icon"><Icon size={23} className={loading ? 'spin' : undefined} /></span>
    <h3>{title}</h3>
    {children}
  </div>;
}
