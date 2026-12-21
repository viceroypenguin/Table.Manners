using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using LinqToDB.Data;
using LinqToDB.SchemaProvider;

namespace Table.Manners;

internal sealed partial class DatabaseWorkspace(DataConnection connection)
{
	private const int MaxPageSize = 500;
	private const int MaxResultSets = 16;
	private const int MaxResultSize = 2 * 1024 * 1024;
	private const int MaxSqlLength = 100_000;
	private const string WriteCount = "__table_manners_write_count";
	private const string SqlServerOutput = " OUTPUT 1 INTO @table_manners_changes";

	private bool IsSqlServer => IsProvider("SqlServer");
	private bool IsPostgreSql => IsProvider("PostgreSQL");
	private bool IsSqlite => IsProvider("SQLite");
	private string Provider => IsSqlServer ? "sqlserver" : IsPostgreSql ? "postgresql" : IsSqlite ? "sqlite" : "unknown";

	public async Task<DatabaseSchema> GetSchemaAsync(CancellationToken cancellationToken)
	{
		var database = await connection.OpenDbConnectionAsync(cancellationToken);
		var tables = await LoadTablesAsync(cancellationToken);
		return new(database.Database, Provider, tables
			.OrderBy(table => table.SchemaName, StringComparer.Ordinal)
			.ThenBy(table => table.TableName, StringComparer.Ordinal)
			.Select(table => new DatabaseTable(
				table.SchemaName ?? "",
				table.TableName!,
				table.IsView ? "view" : "table",
				table.Columns.OrderBy(static column => column.Ordinal).Select(column => new DatabaseColumn(
					column.ColumnName,
					column.ColumnType ?? column.DataType.ToString(),
					column.IsNullable,
					column.IsPrimaryKey,
					column.IsIdentity || column.SkipOnInsert || column.SkipOnUpdate)).ToArray()))
			.ToArray());
	}

	public async Task<RowPage> GetRowsAsync(string? schema, string table, int offset, int limit, CancellationToken cancellationToken)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(offset);
		ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaxPageSize);

		var selected = await FindTableAsync(schema, table, cancellationToken);
		await using var command = await CreateCommandAsync(cancellationToken);
		var columns = string.Join(", ", selected.Columns.OrderBy(static column => column.Ordinal).Select(column => Quote(column.ColumnName)));
		var keys = GetPrimaryKey(selected);
		var orderBy = keys.Length > 0 ? $" ORDER BY {string.Join(", ", keys.Select(column => Quote(column.ColumnName)))}"
			: IsSqlServer ? " ORDER BY (SELECT NULL)" : "";

		var skip = AddParameter(command, offset);
		var take = AddParameter(command, limit + 1);
		var paging = IsSqlServer ? $"OFFSET {skip} ROWS FETCH NEXT {take} ROWS ONLY" : $"LIMIT {take} OFFSET {skip}";
		command.CommandText = $"SELECT {columns} FROM {QualifiedName(selected)}{orderBy} {paging}";

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var (grid, _) = await ReadGridAsync(reader, limit, MaxResultSize, cancellationToken);
		if (grid.Truncated && grid.Rows.Count == 0)
			throw new ArgumentException("A row exceeds the maximum response size. Select its columns with a SQL query.", nameof(table));

		return new(grid.Columns, grid.Rows, grid.Truncated);
	}

	public async Task<QueryResponse> QueryAsync(string sql, CancellationToken cancellationToken, bool allowWrites = false)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(sql);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(sql.Length, MaxSqlLength, nameof(sql));

		var select = allowWrites ? EditableSelect.Parse(sql, Provider) : null;
		await using var command = await CreateCommandAsync(cancellationToken);
		command.CommandText = sql;
		var grids = new List<QueryGrid>();
		IReadOnlyList<DbColumn>? origins = null;
		var remaining = MaxResultSize;
		int affectedRows;
		var behavior = select is not null && !IsSqlite ? CommandBehavior.KeyInfo : CommandBehavior.Default;
		await using (var reader = await command.ExecuteReaderAsync(behavior, cancellationToken))
		{
			do
			{
				if (reader.FieldCount == 0)
					continue;
				if (grids.Count == MaxResultSets)
					throw new ArgumentException($"A query can return at most {MaxResultSets} results.", nameof(sql));
				if (select is not null && grids.Count == 0)
					origins = GetColumnOrigins(reader);
				var visibleCount = behavior == CommandBehavior.KeyInfo ? reader.VisibleFieldCount : reader.FieldCount;
				var (grid, size) = await ReadGridAsync(reader, MaxPageSize, remaining, cancellationToken, visibleCount);
				grids.Add(grid);
				remaining -= size;
			}
			while (await reader.NextResultAsync(cancellationToken));
			affectedRows = Math.Max(reader.RecordsAffected, 0);
		}

		if (select is not null && origins is not null && grids.Count == 1 && affectedRows == 0)
		{
			var editable = await FindEditableGridAsync(select, origins, grids[0].Columns.Length, cancellationToken);
			if (editable is not null)
				grids[0] = grids[0] with { Editable = editable };
		}
		return new(grids, affectedRows);
	}

	public async Task<WriteResponse> InsertAsync(InsertRowRequest request, CancellationToken cancellationToken)
	{
		var table = await FindWritableTableAsync(request.Schema, request.Table, cancellationToken);
		var values = GetValues(table, request.Values, insert: true);
		await using var command = await CreateCommandAsync(cancellationToken);
		var name = QualifiedName(table);
		var output = IsSqlServer ? SqlServerOutput : "";
		command.CommandText = values.Length == 0
			? $"INSERT INTO {name}{output} DEFAULT VALUES"
			: $"INSERT INTO {name} ({string.Join(", ", values.Select(value => Quote(value.Column.ColumnName)))}){output} "
				+ $"VALUES ({string.Join(", ", values.Select(value => AddColumnParameter(command, value)))})";
		return await ExecuteWriteAsync(command, cancellationToken);
	}

	public async Task<WriteResponse> UpdateAsync(UpdateRowRequest request, CancellationToken cancellationToken)
	{
		var table = await FindWritableTableAsync(request.Schema, request.Table, cancellationToken);
		var keys = GetKeyValues(table, request.Key);
		var values = GetValues(table, request.Values, insert: false);
		if (values.Length == 0)
			throw new ArgumentException("Provide at least one column to update.", nameof(request));

		await using var command = await CreateCommandAsync(cancellationToken);
		var output = IsSqlServer ? SqlServerOutput : "";
		var assignments = string.Join(", ", values.Select(value => ColumnComparison(command, value)));
		var predicate = string.Join(" AND ", keys.Select(key => ColumnComparison(command, key)));
		command.CommandText = $"UPDATE {QualifiedName(table)} SET {assignments}{output} WHERE {predicate}";
		return await ExecuteWriteAsync(command, cancellationToken);
	}

	public async Task<WriteResponse> DeleteAsync(DeleteRowRequest request, CancellationToken cancellationToken)
	{
		var table = await FindWritableTableAsync(request.Schema, request.Table, cancellationToken);
		var keys = GetKeyValues(table, request.Key);
		await using var command = await CreateCommandAsync(cancellationToken);
		var output = IsSqlServer ? SqlServerOutput : "";
		var predicate = string.Join(" AND ", keys.Select(key => ColumnComparison(command, key)));
		command.CommandText = $"DELETE FROM {QualifiedName(table)}{output} WHERE {predicate}";
		return await ExecuteWriteAsync(command, cancellationToken);
	}

	private async Task<WriteResponse> ExecuteWriteAsync(DbCommand command, CancellationToken cancellationToken)
	{
		await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
		command.Transaction = connection.Transaction;
		var affected = IsSqlServer
			? await ReadSqlServerWriteCountAsync(command, cancellationToken)
			: await command.ExecuteNonQueryAsync(cancellationToken);
		if (affected == 0)
			return new(0);
		if (affected != 1)
			throw new RowWriteConflictException("The write must affect exactly one row.");

		await transaction.CommitAsync(cancellationToken);
		return new(affected);
	}

	private static async Task<int> ReadSqlServerWriteCountAsync(DbCommand command, CancellationToken cancellationToken)
	{
		// Audit triggers and NOCOUNT can change the driver's reported affected-row count.
		command.CommandText = "DECLARE @table_manners_changes TABLE (changed bit NOT NULL); "
			+ command.CommandText + $"; SELECT COUNT(*) AS [{WriteCount}] FROM @table_manners_changes;";
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		var affected = -1;
		do
		{
			affected = reader.FieldCount == 1 && reader.GetName(0) == WriteCount && await reader.ReadAsync(cancellationToken)
				? reader.GetInt32(0) : -1;
		}
		while (await reader.NextResultAsync(cancellationToken));

		return affected;
	}

	private async Task<DbCommand> CreateCommandAsync(CancellationToken cancellationToken)
	{
		var db = await connection.OpenDbConnectionAsync(cancellationToken);
		var command = db.CreateCommand();
		command.Transaction = connection.Transaction;
		if (connection.CommandTimeout >= 0)
			command.CommandTimeout = connection.CommandTimeout;
		return command;
	}

	private async Task<IReadOnlyList<TableSchema>> LoadTablesAsync(CancellationToken cancellationToken, string? name = null, string? schemaName = null)
	{
		await connection.OpenDbConnectionAsync(cancellationToken);
		cancellationToken.ThrowIfCancellationRequested();
		var schema = connection.DataProvider.GetSchemaProvider().GetSchema(connection, new()
		{
			GetProcedures = false,
			GetForeignKeys = false,
			LoadTable = table => !table.IsSystem && (name is null || table.Name == name)
				&& (schemaName is null || (table.Schema ?? "") == schemaName),
		});
		cancellationToken.ThrowIfCancellationRequested();
		var tables = schema.Tables.Where(static table => !string.IsNullOrEmpty(table.TableName) && table.Columns.Count > 0).ToArray();
		if (IsSqlite)
			await AddSqliteGeneratedColumnsAsync(tables, cancellationToken);
		else if (IsSqlServer || IsPostgreSql)
			await MarkCatalogGeneratedColumnsAsync(tables, name, schemaName, cancellationToken);
		return tables;
	}

	private async Task MarkCatalogGeneratedColumnsAsync(
		TableSchema[] tables, string? name, string? schema, CancellationToken cancellationToken)
	{
		var byName = tables.Where(static table => !table.IsView)
			.ToLookup(static table => (table.SchemaName ?? "", table.TableName!));
		if (byName.Count == 0)
			return;

		await using var command = await CreateCommandAsync(cancellationToken);
		if (IsSqlServer)
		{
			command.CommandText = """
				SELECT owner.name, item.name, info.name
				FROM sys.columns AS info
				JOIN sys.tables AS item ON item.object_id = info.object_id
				JOIN sys.schemas AS owner ON owner.schema_id = item.schema_id
				WHERE (info.is_computed = 1 OR info.is_identity = 1 OR info.system_type_id = 189
					OR COLUMNPROPERTY(info.object_id, info.name, 'GeneratedAlwaysType') > 0)
				""";
			if (schema is not null)
				command.CommandText += $" AND owner.name = {AddParameter(command, schema)}";
			if (name is not null)
				command.CommandText += $" AND item.name = {AddParameter(command, name)}";
		}
		else
		{
			command.CommandText = """
				SELECT table_schema, table_name, column_name
				FROM information_schema.columns
				WHERE (is_generated = 'ALWAYS' OR is_identity = 'YES')
				""";
			if (schema is not null)
				command.CommandText += $" AND table_schema = {AddParameter(command, schema)}";
			if (name is not null)
				command.CommandText += $" AND table_name = {AddParameter(command, name)}";
		}

		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			var key = (reader.GetString(0), reader.GetString(1));
			var nameFromCatalog = reader.GetString(2);
			foreach (var table in byName[key])
			{
				var column = table.Columns.FirstOrDefault(column => column.ColumnName == nameFromCatalog);
				if (column is not null)
				{
					column.SkipOnInsert = true;
					column.SkipOnUpdate = true;
				}
			}
		}
	}

	private async Task AddSqliteGeneratedColumnsAsync(TableSchema[] tables, CancellationToken cancellationToken)
	{
		// SQLite's table_info omits generated columns, while table_xinfo includes their flags.
		foreach (var group in tables.Where(static table => !table.IsView).GroupBy(static table => table.SchemaName ?? "main"))
		{
			var byName = group.ToDictionary(static table => table.TableName!, StringComparer.Ordinal);
			await using var command = await CreateCommandAsync(cancellationToken);
			var schema = AddParameter(command, group.Key);
			var nameFilter = byName.Count == 1 ? $" AND item.name = {AddParameter(command, byName.Keys.Single())}" : "";
			command.CommandText = $"""
				SELECT item.name, info.name, info.type, info.[notnull], info.cid
				FROM {Quote(group.Key)}.sqlite_schema AS item
				CROSS JOIN pragma_table_xinfo(item.name, {schema}) AS info
				WHERE item.type = 'table' AND info.hidden IN (2, 3){nameFilter}
				""";
			await using var reader = await command.ExecuteReaderAsync(cancellationToken);
			while (await reader.ReadAsync(cancellationToken))
			{
				if (!byName.TryGetValue(reader.GetString(0), out var table))
					continue;
				var name = reader.GetString(1);
				var column = table.Columns.FirstOrDefault(column => column.ColumnName == name);
				if (column is null)
				{
					column = new()
					{
						ColumnName = name,
						ColumnType = reader.GetString(2),
						IsNullable = reader.GetInt32(3) == 0,
						Ordinal = reader.GetInt32(4),
						Table = table,
					};
					table.Columns.Add(column);
				}
				column.SkipOnInsert = true;
				column.SkipOnUpdate = true;
			}
		}
	}

	private async Task<TableSchema> FindTableAsync(string? schema, string name, CancellationToken cancellationToken)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(name);
		var matching = await LoadTablesAsync(cancellationToken, name, schema);
		return matching.Count switch
		{
			0 => throw new KeyNotFoundException("The selected database table or view does not exist."),
			1 => matching[0],
			_ => throw new ArgumentException("Specify the schema for the selected table or view.", nameof(schema)),
		};
	}

	private async Task<TableSchema> FindWritableTableAsync(string? schema, string name, CancellationToken cancellationToken)
	{
		var table = await FindTableAsync(schema, name, cancellationToken);
		if (table.IsView)
			throw new ArgumentException("Row writes require a table.", nameof(name));
		return table;
	}

	private static ColumnSchema[] GetPrimaryKey(TableSchema table) =>
		table.Columns.Where(static column => column.IsPrimaryKey).OrderBy(static column => column.PrimaryKeyOrder).ToArray();

	private bool IsProvider(string provider) => string.Equals(connection.DataProvider.Name, provider, StringComparison.Ordinal)
		|| connection.DataProvider.Name.StartsWith(provider + ".", StringComparison.Ordinal);

	private static ColumnValue[] GetKeyValues(TableSchema table, Dictionary<string, JsonElement> key)
	{
		ArgumentNullException.ThrowIfNull(key);
		var columns = GetPrimaryKey(table);
		if (columns.Length == 0)
			throw new ArgumentException("Updating or deleting a row requires a primary key.", nameof(key));
		if (columns.Length != key.Count || columns.Any(column => !key.TryGetValue(column.ColumnName, out var value) || value.ValueKind == JsonValueKind.Null))
			throw new ArgumentException("Provide a non-null value for every primary key column and no other columns.", nameof(key));
		return columns.Select(column => new ColumnValue(column, key[column.ColumnName])).ToArray();
	}

	private static ColumnValue[] GetValues(TableSchema table, Dictionary<string, JsonElement> values, bool insert)
	{
		ArgumentNullException.ThrowIfNull(values);
		var columns = table.Columns.ToDictionary(static column => column.ColumnName, StringComparer.Ordinal);
		var result = new List<ColumnValue>(values.Count);
		foreach (var (name, value) in values)
		{
			if (!columns.TryGetValue(name, out var column))
				throw new ArgumentException($"Column '{name}' does not exist in the selected table.", nameof(values));
			if (column.IsIdentity || (insert ? column.SkipOnInsert : column.SkipOnUpdate))
				throw new ArgumentException($"Column '{name}' is generated by the database.", nameof(values));
			if (value.ValueKind == JsonValueKind.Null && !column.IsNullable)
				throw new ArgumentException($"Column '{name}' does not allow null values.", nameof(values));
			result.Add(new(column, value));
		}
		return result.ToArray();
	}

	private string QualifiedName(TableSchema table) => string.IsNullOrEmpty(table.SchemaName)
		? Quote(table.TableName!) : $"{Quote(table.SchemaName)}.{Quote(table.TableName!)}";

	private string Quote(string identifier) => IsSqlServer
		? "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]"
		: "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

	private string ColumnComparison(DbCommand command, ColumnValue value) =>
		$"{Quote(value.Column.ColumnName)} = {AddColumnParameter(command, value)}";

	private string AddColumnParameter(DbCommand command, ColumnValue value)
	{
		var parameter = AddParameter(command, DatabaseValues.ToParameter(value.Column, value.Value, IsSqlServer));
		return IsPostgreSql ? value.Column.ColumnType switch
		{
			"jsonb" => $"CAST({parameter} AS jsonb)",
			"json" => $"CAST({parameter} AS json)",
			"xml" => $"CAST({parameter} AS xml)",
			_ => parameter,
		} : parameter;
	}

	private static string AddParameter(DbCommand command, object? value)
	{
		var parameter = command.CreateParameter();
		parameter.ParameterName = "@p" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
		parameter.Value = value ?? DBNull.Value;
		command.Parameters.Add(parameter);
		return parameter.ParameterName;
	}

	private async Task<(QueryGrid Grid, int Size)> ReadGridAsync(
		DbDataReader reader, int limit, int budget, CancellationToken cancellationToken, int? visibleFieldCount = null)
	{
		var columns = Enumerable.Range(0, visibleFieldCount ?? reader.FieldCount).Select(reader.GetName).ToArray();
		var rows = new List<object?[]>();
		var size = 0;
		var isSqlServer = IsSqlServer;
		while (await reader.ReadAsync(cancellationToken))
		{
			if (rows.Count == limit || size >= budget)
				return (new(columns, rows, Truncated: true), size);

			var row = new object?[columns.Length];
			var rowSize = 16L;
			for (var column = 0; column < row.Length; column++)
			{
				var cell = DatabaseValues.ReadCell(reader, column, isSqlServer);
				rowSize += 32L + (cell is string text ? 2L * text.Length : 0L);
				if (rowSize > budget - size)
					return (new(columns, rows, Truncated: true), size);
				row[column] = cell;
			}
			size += (int)rowSize;
			rows.Add(row);
		}
		return (new(columns, rows, Truncated: false), size);
	}

	private readonly record struct ColumnValue(ColumnSchema Column, JsonElement Value);
}
