import { ChevronDown, ChevronRight, Folder, Search, Table2, X } from 'lucide-react';
import { useState } from 'react';
import type { Table } from './api';

export function tableId(table: Table): string {
  return JSON.stringify([table.schema, table.name]);
}

export default function Sidebar({ tables, selected, onSelect, open, onClose }: {
  tables: Table[];
  selected?: Table;
  onSelect: (table: Table) => void;
  open: boolean;
  onClose: () => void;
}) {
  const [search, setSearch] = useState('');
  const [collapsed, setCollapsed] = useState<Set<string>>(new Set());
  const filter = search.trim().toLocaleLowerCase();
  const groups = new Map<string, Table[]>();

  for (const table of tables) {
    if (!`${table.schema}.${table.name}`.toLocaleLowerCase().includes(filter)) continue;
    const group = groups.get(table.schema) ?? [];
    group.push(table);
    groups.set(table.schema, group);
  }

  function toggleGroup(schema: string) {
    setCollapsed((previous) => {
      const next = new Set(previous);
      if (next.has(schema)) next.delete(schema);
      else next.add(schema);
      return next;
    });
  }

  return (
    <>
      {open && <button className="sidebar-backdrop" aria-label="Close object browser" onClick={onClose} />}
      <aside className={`sidebar${open ? ' sidebar-open' : ''}`} id="object-browser" aria-label="Database objects">
        <div className="sidebar-heading">
          <h2>Objects</h2>
          <span className="object-count" aria-label={`${tables.length} database objects`}>{tables.length}</span>
          <button className="icon-button close-sidebar" aria-label="Close object browser" onClick={onClose}><X size={17} /></button>
        </div>
        <label className="object-search">
          <Search size={16} aria-hidden="true" />
          <input value={search} onChange={(event) => setSearch(event.target.value)} aria-label="Filter database objects" placeholder="Filter objects…" type="search" />
        </label>
        <nav className="object-list" aria-label="Schemas and tables">
          {[...groups].map(([schema, objects]) => {
            const expanded = Boolean(filter) || !collapsed.has(schema);
            const Chevron = expanded ? ChevronDown : ChevronRight;
            return (
              <div className="schema-group" key={schema}>
                <button className="schema-toggle" aria-expanded={expanded} onClick={() => toggleGroup(schema)} disabled={Boolean(filter)}>
                  <Chevron size={14} /> <Folder size={15} /> <span>{schema || 'Default schema'}</span>
                </button>
                {expanded && <ul>
                  {objects.map((table) => {
                    const id = tableId(table);
                    const active = selected !== undefined && tableId(selected) === id;
                    return (
                      <li key={id}>
                        <button className={`object-link${active ? ' object-active' : ''}`} aria-current={active ? 'true' : undefined} onClick={() => onSelect(table)} title={[table.schema, table.name].filter(Boolean).join('.')}>
                          <Table2 size={15} aria-hidden="true" />
                          <span>{table.name}</span>
                          {table.kind === 'view' && <small>View</small>}
                        </button>
                      </li>
                    );
                  })}
                </ul>}
              </div>
            );
          })}
          {groups.size === 0 && <p className="sidebar-empty">{filter ? 'No matching objects.' : 'No objects available.'}</p>}
        </nav>
      </aside>
    </>
  );
}
