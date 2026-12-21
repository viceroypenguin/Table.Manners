import { ArrowLeft, ArrowRight, CircleAlert, RotateCw } from 'lucide-react';
import { useEffect, useState } from 'react';
import { errorMessage, loadRows, saveRow } from './api';
import type { Cell, Page, Table } from './api';
import { Grid, Placeholder } from './Grid';

const pageSize = 50;
type BrowseState = { key: string; page: Page } | { key: string; error: string };

export default function TableBrowser({ table, allowWrites, active = true, embedded = false }: {
  table?: Table;
  allowWrites: boolean;
  active?: boolean;
  embedded?: boolean;
}) {
  const [pageOffsets, setPageOffsets] = useState([0]);
  const [rowsVersion, setRowsVersion] = useState(0);
  const [browse, setBrowse] = useState<BrowseState>();
  const offset = pageOffsets.at(-1) ?? 0;
  const browseKey = JSON.stringify([offset, rowsVersion]);
  const currentBrowse = browse?.key === browseKey ? browse : undefined;
  const page = currentBrowse && 'page' in currentBrowse ? currentBrowse.page : undefined;
  const browseError = currentBrowse && 'error' in currentBrowse ? currentBrowse.error : undefined;
  const loadingRows = table !== undefined && currentBrowse === undefined;

  useEffect(() => {
    if (!active || !table || currentBrowse) return;
    const controller = new AbortController();
    loadRows(table, offset, pageSize, controller.signal)
      .then((result) => { if (!controller.signal.aborted) setBrowse({ key: browseKey, page: result }); })
      .catch((cause: unknown) => { if (!controller.signal.aborted) setBrowse({ key: browseKey, error: errorMessage(cause) }); });
    return () => controller.abort();
  }, [active, table, offset, browseKey, currentBrowse]);

  function previousPage() {
    setPageOffsets((offsets) => offsets.length > 1 ? offsets.slice(0, -1) : offsets);
  }

  function refreshRows() {
    setRowsVersion((version) => version + 1);
  }

  async function mutate(method: 'POST' | 'PATCH' | 'DELETE', values: Record<string, Cell>, key?: Record<string, Cell>) {
    if (!table) return;
    const change = await saveRow(method, table, values, key);
    if (change.affectedRows === 0) throw new Error('No row was changed. Refresh the table to see the latest rows.');
    if (method === 'DELETE' && page?.rows.length === 1 && offset > 0) previousPage();
    refreshRows();
  }

  const keyOrdinals = table?.columns.filter((column) => column.primaryKey)
    .map((column) => page?.columns.indexOf(column.name) ?? -1) ?? [];
  const hasKey = keyOrdinals.length > 0 && keyOrdinals.every((index) => index >= 0);
  const canWrite = allowWrites && table?.kind === 'table';

  return (
    <section className={embedded ? "browse-surface browse-embedded" : "surface browse-surface"} aria-busy={loadingRows}>
      <div className="surface-toolbar">
        <h2>Rows</h2>
        {table && <button className="button button-secondary refresh-button" type="button" onClick={refreshRows} disabled={loadingRows} aria-label="Refresh rows"><RotateCw size={16} /><span>Refresh</span></button>}
      </div>

      {loadingRows && <Placeholder loading title="Loading rows…" />}
      {!table && <Placeholder title="No database objects to browse." />}
      {browseError && <div className="query-error" role="alert"><CircleAlert size={19} /><div><strong>Couldn’t load rows</strong><p>{browseError}</p></div></div>}
      {table && page && <Grid
        key={offset}
        label={`${[table.schema, table.name].filter(Boolean).join('.')} rows`}
        columns={page.columns}
        rows={page.rows}
        metadata={table.columns}
        offset={offset}
        editing={canWrite ? {
          columnNames: page.columns,
          keyOrdinals: hasKey ? keyOrdinals : [],
          onUpdate: (key, values) => mutate('PATCH', values, key),
          onAdd: (values) => mutate('POST', values),
          onDelete: hasKey ? (key) => mutate('DELETE', {}, key) : undefined,
        } : undefined}
      />}
      {table && page?.rows.length === 0 && <Placeholder title={offset > 0 ? 'No rows on this page.' : 'This object has no rows.'} />}
      {table && <footer className="browse-footer">
        <span role="status">{page && page.rows.length > 0 ? `Rows ${(offset + 1).toLocaleString()}–${(offset + page.rows.length).toLocaleString()}` : page ? '0 rows' : 'Rows'}</span>
        <div className="pagination" aria-label="Row pages">
          <button className="button button-secondary" type="button" disabled={offset === 0 || loadingRows} onClick={previousPage}><ArrowLeft size={15} /> Previous</button>
          <button className="button button-secondary" type="button" disabled={!page?.hasMore || page.rows.length === 0 || loadingRows} onClick={() => { if (page) setPageOffsets((offsets) => [...offsets, offset + page.rows.length]); }}>Next <ArrowRight size={15} /></button>
        </div>
      </footer>}
    </section>
  );
}
