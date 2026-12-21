import { defaultKeymap, history, historyKeymap } from '@codemirror/commands';
import { MSSQL, PostgreSQL, SQLite, StandardSQL, sql as sqlLanguage } from '@codemirror/lang-sql';
import { defaultHighlightStyle, syntaxHighlighting } from '@codemirror/language';
import { EditorState } from '@codemirror/state';
import { EditorView, highlightActiveLine, keymap, lineNumbers } from '@codemirror/view';
import { CircleAlert, LoaderCircle, Play, Terminal } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { errorMessage, runSql, saveRow } from './api';
import type { Cell, QueryResponse, Schema, Table } from './api';
import { Grid, Placeholder } from './Grid';
import TableBrowser from './TableBrowser';

const editorTheme = EditorView.theme({
  '&': { height: '100%', backgroundColor: '#fcfbfe', color: '#282338' },
  '&.cm-focused': { outline: 'none' },
  '.cm-scroller': { fontFamily: '"JetBrains Mono Variable", ui-monospace, monospace', fontSize: '13px', lineHeight: '1.8' },
  '.cm-content': { padding: '14px 8px', caretColor: '#5d46b8' },
  '.cm-gutters': { backgroundColor: '#f6f4fa', color: '#827b91', borderRight: '1px solid #edeaf3' },
  '.cm-lineNumbers .cm-gutterElement': { minWidth: '31px', padding: '0 9px 0 6px' },
  '.cm-activeLine': { backgroundColor: '#f5f1fc' },
});

const dialects = { sqlserver: MSSQL, postgresql: PostgreSQL, sqlite: SQLite, unknown: StandardSQL };
type Execution = { statement: string; response: QueryResponse; elapsed: number };

async function executeStatement(statement: string): Promise<Execution> {
  const started = performance.now();
  const response = await runSql(statement);
  return { statement, response, elapsed: Math.round(performance.now() - started) };
}

export default function SqlWorkspace({ id, initialSql, table, provider, active, allowWrites, tables }: {
  id: string;
  initialSql: string;
  table?: Table;
  provider: Schema['provider'];
  active: boolean;
  allowWrites: boolean;
  tables: Table[];
}) {
  const container = useRef<HTMLDivElement>(null);
  const editor = useRef<EditorView | null>(null);
  const autoRunStarted = useRef(false);
  const execute = useRef<() => void>(() => undefined);
  const operation = useRef(false);
  const [sql, setSql] = useState(initialSql);
  const [running, setRunning] = useState(false);
  const [writing, setWriting] = useState(false);
  const [error, setError] = useState<string>();
  const [refreshError, setRefreshError] = useState<string>();
  const [execution, setExecution] = useState<Execution>();
  const [resultIndex, setResultIndex] = useState(0);
  const [dataView, setDataView] = useState<'results' | 'rows'>('results');

  async function run() {
    const statement = editor.current?.state.doc.toString().trim() ?? sql.trim();
    if (!statement || operation.current) return;

    operation.current = true;
    setRunning(true);
    setDataView('results');
    setError(undefined);
    setRefreshError(undefined);
    setExecution(undefined);
    try {
      setExecution(await executeStatement(statement));
      setResultIndex(0);
    } catch (cause) {
      setError(errorMessage(cause));
    } finally {
      operation.current = false;
      setRunning(false);
    }
  }

  execute.current = () => { void run(); };

  useEffect(() => {
    if (!container.current) return;
    const view = new EditorView({
      parent: container.current,
      state: EditorState.create({
        doc: initialSql,
        extensions: [
          editorTheme,
          lineNumbers(),
          highlightActiveLine(),
          history(),
          sqlLanguage({ dialect: dialects[provider] ?? StandardSQL }),
          syntaxHighlighting(defaultHighlightStyle),
          EditorView.contentAttributes.of({ 'aria-label': 'SQL query', spellcheck: 'false' }),
          EditorView.updateListener.of((update) => {
            if (update.docChanged) setSql(update.state.doc.toString());
          }),
          keymap.of([{ key: 'Mod-Enter', run: () => { execute.current(); return true; } }, ...defaultKeymap, ...historyKeymap]),
        ],
      }),
    });
    editor.current = view;
    return () => {
      editor.current = null;
      view.destroy();
    };
  }, [initialSql, provider]);

  useEffect(() => {
    if (!active) return;
    editor.current?.requestMeasure();
    if (table && !autoRunStarted.current) {
      autoRunStarted.current = true;
      execute.current();
    }
  }, [active, table]);

  const response = execution?.response;
  const result = response?.results[resultIndex];
  const edit = allowWrites ? result?.editable : undefined;
  const metadata = edit ? tables.find((table) => table.schema === edit.schema && table.name === edit.table && table.kind === 'table') : undefined;
  const fullProjection = metadata?.columns.every((column) => column.generated || edit?.columns.includes(column.name)) === true;
  const shortcut = /Mac/i.test(navigator.platform) ? '⌘ ↵' : 'Ctrl ↵';

  async function mutate(method: 'POST' | 'PATCH' | 'DELETE', values: Record<string, Cell>, key?: Record<string, Cell>) {
    if (!edit || !execution || operation.current) throw new Error('This result is unavailable for editing.');
    operation.current = true;
    setWriting(true);
    setRefreshError(undefined);
    try {
      const target = { schema: edit.schema, name: edit.table };
      const change = await saveRow(method, target, values, key);
      if (change.affectedRows === 0) throw new Error('No row was changed. Run the query again to see the latest rows.');

      // Editable results come from a single SELECT. Refresh that exact statement without running editor changes.
      try {
        const fresh = await executeStatement(execution.statement);
        setExecution(fresh);
        if (fresh.response.results.length <= resultIndex) setResultIndex(0);
      } catch (cause) {
        setRefreshError(errorMessage(cause));
      }
    } finally {
      operation.current = false;
      setWriting(false);
    }
  }

  return (
    <section className="sql-workspace" id={`${id}-panel`} role="tabpanel" aria-labelledby={`${id}-tab`} hidden={!active}>
      <section className="surface query-surface">
        <div className="surface-toolbar">
          <h2><Terminal size={17} /> Query</h2>
          <button className="button button-primary run-button" disabled={running || writing || !sql.trim()} onClick={() => void run()}>
            {running ? <LoaderCircle size={16} className="spin" /> : <Play size={16} />}
            {running ? 'Running…' : 'Run query'} <kbd title="Run query shortcut">{shortcut}</kbd>
          </button>
        </div>
        <div className="sql-editor" ref={container} />
      </section>
      <section className="surface results-surface" aria-label="Query output">
        <div className="surface-toolbar">
          {table ? <div className="data-view-switch" role="group" aria-label="Output view">
            <button type="button" aria-pressed={dataView === 'results'} onClick={() => setDataView('results')}>Results</button>
            <button type="button" aria-pressed={dataView === 'rows'} onClick={() => setDataView('rows')}>Table rows</button>
          </div> : <h2>Results</h2>}
          {execution && dataView === 'results' && <p className="result-time" role="status">{execution.elapsed.toLocaleString()} ms</p>}
        </div>
        <div className="data-view" hidden={dataView !== 'results'} aria-busy={running || writing}>
          {response && response.results.length > 1 && <div className="result-tabs" aria-label="Result sets">
            {response.results.map((_, index) => <button key={index} className={index === resultIndex ? 'result-tab result-active' : 'result-tab'} aria-pressed={index === resultIndex} disabled={writing} onClick={() => setResultIndex(index)}>Result {index + 1}</button>)}
          </div>}
          {refreshError && <div className="query-error" role="alert"><CircleAlert size={19} /><div><strong>Row saved. Results could not be refreshed.</strong><p>{refreshError}</p></div></div>}
          <div className="result-content">
            {running && <Placeholder loading title="Running query…" />}
            {error && <div className="query-error" role="alert"><CircleAlert size={19} /><div><strong>Query failed</strong><p>{error}</p></div></div>}
            {!running && !error && !response && <Placeholder title="Run a query to see its results." />}
            {response && !result && <Placeholder title="Query completed">
              {response.affectedRows >= 0 && <p>{response.affectedRows.toLocaleString()} {response.affectedRows === 1 ? 'row' : 'rows'} affected.</p>}
            </Placeholder>}
            {result && <Grid
              key={JSON.stringify([execution?.statement, resultIndex])}
              label={`Query result ${resultIndex + 1}`}
              columns={result.columns}
              rows={result.rows}
              metadata={metadata?.columns}
              editing={edit && !refreshError ? {
                columnNames: edit.columns,
                keyOrdinals: edit.keyOrdinals,
                onUpdate: (key, values) => mutate('PATCH', values, key),
                onAdd: fullProjection ? (values) => mutate('POST', values) : undefined,
                onDelete: fullProjection ? (key) => mutate('DELETE', {}, key) : undefined,
              } : undefined}
            />}
          </div>
          {result && <div className="result-footer" role="status">
            {result.rows.length.toLocaleString()} {result.rows.length === 1 ? 'row' : 'rows'}{result.truncated && <span className="truncated" title="The result reached the server’s row limit">Truncated</span>}
          </div>}
        </div>
        {table && <div className="data-view" hidden={dataView !== 'rows'}>
          <TableBrowser table={table} allowWrites={allowWrites} active={active && dataView === 'rows'} embedded />
        </div>}
      </section>
    </section>
  );
}
