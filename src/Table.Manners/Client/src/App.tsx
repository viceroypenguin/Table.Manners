import {
  ChevronRight, Database, Layers3, Menu, Table2, Terminal,
} from 'lucide-react';
import { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { errorMessage, loadOptions, loadSchema } from './api';
import type { Options, Schema, Table } from './api';
import { Placeholder } from './Grid';
import QueryTabs from './QueryTabs';
import Sidebar, { tableId } from './Sidebar';
import TableBrowser from './TableBrowser';

const SqlWorkspace = lazy(() => import('./SqlWorkspace'));

const providerNames: Record<Schema['provider'], string> = {
  sqlserver: 'SQL Server', postgresql: 'PostgreSQL', sqlite: 'SQLite', unknown: 'SQL',
};

type Catalog = { schema: Schema; options: Options };
type QueryTab = { id: string; title: string; initialSql: string; table?: Table };
type Workbench = { tabs: QueryTab[]; activeId?: string };

function starterQuery(provider: Schema['provider'], table: Table): string {
  if (provider === 'sqlserver') {
    const quote = (name: string) => `[${name.replaceAll(']', ']]')}]`;
    const object = [table.schema, table.name].filter(Boolean).map(quote).join('.');
    return `SELECT TOP (100) *\nFROM ${object};`;
  }
  const quote = (name: string) => `"${name.replaceAll('"', '""')}"`;
  const object = [table.schema, table.name].filter(Boolean).map(quote).join('.');
  return `SELECT *\nFROM ${object}${provider === 'unknown' ? '' : '\nLIMIT 100'};`;
}

export default function App() {
  const [catalog, setCatalog] = useState<Catalog>();
  const [catalogError, setCatalogError] = useState<string>();
  const [catalogVersion, setCatalogVersion] = useState(0);
  const [selectedId, setSelectedId] = useState<string>();
  const [sidebarOpen, setSidebarOpen] = useState(false);
  const [workbench, setWorkbench] = useState<Workbench>({ tabs: [] });
  const nextTabId = useRef(1);
  const nextQueryNumber = useRef(1);

  const tables = catalog?.schema.tables ?? [];
  const allowSql = catalog?.options.allowSql === true;
  const activeTab = workbench.tabs.find((tab) => tab.id === workbench.activeId);
  const browseTable = tables.find((table) => tableId(table) === selectedId) ?? tables[0];
  const table = allowSql ? activeTab?.table : browseTable;
  const primaryKey = table?.columns.filter((column) => column.primaryKey) ?? [];

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([loadSchema(controller.signal), loadOptions(controller.signal)])
      .then(([schema, options]) => {
        if (controller.signal.aborted) return;
        setCatalog({ schema, options });
        const first = schema.tables[0];
        if (options.allowSql && first) {
          const tab = { id: `query-${nextTabId.current++}`, title: first.name, table: first, initialSql: starterQuery(schema.provider, first) };
          setWorkbench({ tabs: [tab], activeId: tab.id });
        }
      })
      .catch((cause: unknown) => { if (!controller.signal.aborted) setCatalogError(errorMessage(cause)); });
    return () => controller.abort();
  }, [catalogVersion]);

  function selectTable(selected: Table) {
    setSidebarOpen(false);
    if (!catalog?.options.allowSql) {
      setSelectedId(tableId(selected));
      return;
    }

    const selectedTableId = tableId(selected);
    const tab = { id: `query-${nextTabId.current++}`, title: selected.name, table: selected, initialSql: starterQuery(catalog.schema.provider, selected) };
    setWorkbench((state) => {
      const existing = state.tabs.find((item) => item.table && tableId(item.table) === selectedTableId);
      return existing
        ? { ...state, activeId: existing.id }
        : { tabs: [...state.tabs, tab], activeId: tab.id };
    });
  }

  function addQuery() {
    const tab = { id: `query-${nextTabId.current++}`, title: `Query ${nextQueryNumber.current++}`, initialSql: '' };
    setWorkbench((state) => ({ tabs: [...state.tabs, tab], activeId: tab.id }));
  }

  function closeQuery(id: string) {
    setWorkbench((state) => {
      const index = state.tabs.findIndex((tab) => tab.id === id);
      if (index === -1) return state;
      const tabs = state.tabs.filter((tab) => tab.id !== id);
      const activeId = state.activeId === id ? (tabs[index] ?? tabs[index - 1])?.id : state.activeId;
      return { tabs, activeId };
    });
  }

  const database = catalog?.schema.database || 'Database';
  const catalogLoading = !catalog && !catalogError;
  const title = allowSql ? activeTab?.title ?? 'SQL workspace' : table?.name ?? 'Database';

  return (
    <div className="app-shell">
      <header className="app-bar">
        <div className="brand">
          <button type="button" className="icon-button sidebar-menu" aria-controls="object-browser" aria-expanded={sidebarOpen} aria-label="Open object browser" onClick={() => setSidebarOpen(!sidebarOpen)}><Menu size={20} /></button>
          <span className="brand-mark"><Layers3 size={21} strokeWidth={1.9} /></span>
          <span className="brand-name">Table Manners</span>
        </div>
        <div className="connection" title={catalog ? `Connected to ${database}` : undefined}>
          <span className={`connection-dot${catalog ? ' connected' : catalogError ? ' connection-error' : ''}`} />
          <span>{catalog ? database : catalogError ? 'Unavailable' : 'Connecting…'}</span>
          {catalog && <span className="connection-type">{providerNames[catalog.schema.provider]}</span>}
        </div>
      </header>

      <div className="app-content">
        <Sidebar tables={tables} selected={table} onSelect={selectTable} open={sidebarOpen} onClose={() => setSidebarOpen(false)} />
        <main className={`workspace${allowSql ? ' workspace-workbench' : ''}`} id="workspace">
          <div className="workspace-heading">
            <nav className="breadcrumbs" aria-label="Current location">
              <Database size={14} aria-hidden="true" /> <span>{database}</span>
              {table?.schema && table.schema !== database && <><ChevronRight size={14} aria-hidden="true" /><span>{table.schema}</span></>}
            </nav>
            <div className="object-heading">
              <span className="object-heading-icon">{allowSql && !table ? <Terminal size={23} /> : <Table2 size={23} />}</span>
              <div>
                <h1>{title}</h1>
                {table && <div className="object-meta">
                  <span>{table.kind === 'view' ? 'View' : 'Table'}</span>
                  <span>{table.columns.length} {table.columns.length === 1 ? 'column' : 'columns'}</span>
                  {primaryKey.length > 0 && <span title="Primary key">PK <code>{primaryKey.map((column) => column.name).join(', ')}</code></span>}
                </div>}
              </div>
            </div>
          </div>

          {catalogLoading && <div className="surface catalog-placeholder"><Placeholder loading title="Loading database…" /></div>}
          {catalogError && <div className="surface catalog-placeholder"><Placeholder title="Couldn’t load the database">
            <p>{catalogError}</p>
            <button className="button button-secondary" onClick={() => { setCatalogError(undefined); setCatalogVersion((version) => version + 1); }}>Try again</button>
          </Placeholder></div>}

          {catalog && (allowSql ? <>
            <QueryTabs
              tabs={workbench.tabs}
              activeId={workbench.activeId}
              onSelect={(id) => setWorkbench((state) => ({ ...state, activeId: id }))}
              onClose={closeQuery}
              onAdd={addQuery}
            />
            <div className="query-stack">
              {workbench.tabs.length === 0 && <div className="surface"><Placeholder title="Open a table or start a new query." /></div>}
              <Suspense fallback={activeTab && <div className="surface" id={`${activeTab.id}-panel`} role="tabpanel" aria-labelledby={`${activeTab.id}-tab`}><Placeholder loading title="Loading SQL editor…" /></div>}>
                {workbench.tabs.map((query) => <SqlWorkspace
                  key={query.id}
                  id={query.id}
                  initialSql={query.initialSql}
                  table={query.table}
                  provider={catalog.schema.provider}
                  active={query.id === workbench.activeId}
                  allowWrites={catalog.options.allowWrites}
                  tables={catalog.schema.tables}
                />)}
              </Suspense>
            </div>
          </> : <TableBrowser key={browseTable ? tableId(browseTable) : undefined} table={browseTable} allowWrites={catalog.options.allowWrites} />)}
        </main>
      </div>
    </div>
  );
}
