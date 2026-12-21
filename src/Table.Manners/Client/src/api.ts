export type Cell = string | number | boolean | null;

export interface Column {
  name: string;
  dataType: string;
  nullable: boolean;
  primaryKey: boolean;
  generated: boolean;
}

export interface Table {
  schema: string;
  name: string;
  kind: 'table' | 'view';
  columns: Column[];
}

export interface Schema {
  database: string;
  provider: 'sqlserver' | 'postgresql' | 'sqlite' | 'unknown';
  tables: Table[];
}

export interface Options {
  allowSql: boolean;
  allowWrites: boolean;
}

export interface Page {
  columns: string[];
  rows: Cell[][];
  hasMore: boolean;
}

export interface QueryResult {
  columns: string[];
  rows: Cell[][];
  truncated: boolean;
  editable?: QueryEdit | null;
}

export interface QueryEdit {
  schema: string;
  table: string;
  columns: (string | null)[];
  keyOrdinals: number[];
}

export interface QueryResponse {
  results: QueryResult[];
  affectedRows: number;
}

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

async function request<T>(path: string, options?: RequestInit): Promise<T> {
  const response = await fetch(`./api/${path}`, options);
  if (!response.ok) {
    const problem: ProblemDetails | null = await response.json().catch(() => null);
    const validation = problem?.errors && Object.values(problem.errors).flat().join(' ');
    throw new Error(problem?.detail || validation || problem?.title || `The request failed (${response.status}).`);
  }
  return await response.json() as T;
}

function command<T>(path: string, method: string, body: unknown): Promise<T> {
  return request<T>(path, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });
}

export function loadSchema(signal: AbortSignal): Promise<Schema> {
  return request<Schema>('schema', { signal });
}

export function loadOptions(signal: AbortSignal): Promise<Options> {
  return request<Options>('options', { signal });
}

export function loadRows(table: Table, offset: number, limit: number, signal: AbortSignal): Promise<Page> {
  const query = new URLSearchParams({ schema: table.schema, table: table.name, offset: String(offset), limit: String(limit) });
  return request<Page>(`rows?${query}`, { signal });
}

export function runSql(sql: string): Promise<QueryResponse> {
  return command<QueryResponse>('query', 'POST', { sql });
}

export function saveRow(
  method: 'POST' | 'PATCH' | 'DELETE',
  table: Pick<Table, 'schema' | 'name'>,
  values: Record<string, Cell>,
  key?: Record<string, Cell>,
): Promise<{ affectedRows: number }> {
  return command('rows', method, {
    schema: table.schema,
    table: table.name,
    ...(key === undefined ? {} : { key }),
    ...(method === 'DELETE' ? {} : { values }),
  });
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'An unexpected error occurred.';
}
