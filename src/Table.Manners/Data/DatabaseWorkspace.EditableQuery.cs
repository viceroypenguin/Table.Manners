using System.Data.Common;

namespace Table.Manners;

internal sealed partial class DatabaseWorkspace
{
	private static IReadOnlyList<DbColumn>? GetColumnOrigins(DbDataReader reader)
	{
		try
		{
			return reader.GetColumnSchema().Where(static column => column.IsHidden != true)
				.OrderBy(static column => column.ColumnOrdinal).ToArray();
		}
		catch (Exception exception) when (exception is DbException or NotSupportedException or InvalidOperationException)
		{
			return null;
		}
	}

	private async Task<EditableQueryGrid?> FindEditableGridAsync(
		EditableSelect select, IReadOnlyList<DbColumn> origins, int columnCount, CancellationToken cancellationToken)
	{
		if (origins.Count != columnCount || (select.Projection is { } projection && projection.Length != columnCount))
			return null;
		try
		{
			var source = await ResolveQuerySourceAsync(select, cancellationToken);
			if (source is not { } resolved)
				return null;

			var (schema, name, catalog) = resolved;
			var tables = await LoadTablesAsync(cancellationToken, name, schema);
			if (tables.Count != 1 || tables[0].IsView)
				return null;
			var table = tables[0];
			var keys = GetPrimaryKey(table);
			if (keys.Length == 0)
				return null;

			var keyOrdinals = new int[keys.Length];
			Array.Fill(keyOrdinals, -1);
			var mapped = new string?[columnCount];
			var writable = new HashSet<string>(StringComparer.Ordinal);
			for (var ordinal = 0; ordinal < columnCount; ordinal++)
			{
				var origin = origins[ordinal];
				if (origin.ColumnOrdinal != ordinal)
					return null;
				var projectedColumn = select.Projection?[ordinal];
				if (select.Projection is not null && projectedColumn is null)
					continue;
				var baseColumn = origin.BaseColumnName;
				if (IsSqlServer && string.IsNullOrEmpty(baseColumn) && origin.IsAliased == false)
					baseColumn = origin.ColumnName;
				var baseSchema = IsSqlite ? origin.BaseCatalogName : origin.BaseSchemaName;
				if (string.IsNullOrEmpty(baseColumn) || baseSchema != schema || origin.BaseTableName != name
					|| (!IsSqlite && !string.IsNullOrEmpty(origin.BaseCatalogName) && origin.BaseCatalogName != catalog)
					|| (projectedColumn is not null && !string.Equals(projectedColumn, baseColumn,
						IsPostgreSql ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
					return null;
				var column = table.Columns.FirstOrDefault(column => column.ColumnName == baseColumn);
				if (column is null)
					return null;
				if (column.IsPrimaryKey)
				{
					var key = Array.IndexOf(keys, column);
					if (keyOrdinals[key] != -1)
						return null;
					keyOrdinals[key] = ordinal;
					mapped[ordinal] = column.ColumnName;
				}
				else if (!column.IsIdentity && !column.SkipOnInsert && !column.SkipOnUpdate && origin.IsReadOnly != true
					&& writable.Add(column.ColumnName))
				{
					mapped[ordinal] = column.ColumnName;
				}
			}
			return keyOrdinals.Contains(-1) ? null : new(schema, name, mapped, keyOrdinals);
		}
		catch (Exception exception) when (exception is DbException or NotSupportedException or InvalidOperationException)
		{
			// Optional provenance may be unavailable to a connection that can execute the original query.
			return null;
		}
	}

	private async Task<(string Schema, string Name, string Catalog)?> ResolveQuerySourceAsync(
		EditableSelect select, CancellationToken cancellationToken)
	{
		await using var command = await CreateCommandAsync(cancellationToken);
		if (IsSqlite)
		{
			var tableParameter = AddParameter(command, select.Table);
			command.CommandText = $"SELECT [schema], name, type FROM pragma_table_list WHERE name = {tableParameter} COLLATE NOCASE";
			if (select.Schema is not null)
				command.CommandText += $" AND [schema] = {AddParameter(command, select.Schema)} COLLATE NOCASE";
			await using var sqliteReader = await command.ExecuteReaderAsync(cancellationToken);
			if (!await sqliteReader.ReadAsync(cancellationToken) || sqliteReader.GetString(2) != "table")
				return null;
			var result = (sqliteReader.GetString(0), sqliteReader.GetString(1), command.Connection!.Database);
			return await sqliteReader.ReadAsync(cancellationToken) ? null : result;
		}

		var relation = select.Schema is null ? Quote(select.Table) : $"{Quote(select.Schema)}.{Quote(select.Table)}";
		var parameter = AddParameter(command, relation);
		command.CommandText = IsSqlServer
			? $"SELECT OBJECT_SCHEMA_NAME(source.id), OBJECT_NAME(source.id) FROM (SELECT OBJECT_ID({parameter}, 'U')) AS source(id) WHERE source.id IS NOT NULL"
			: $"""
				SELECT owner.nspname, source.relname
				FROM pg_catalog.pg_class AS source
				JOIN pg_catalog.pg_namespace AS owner ON owner.oid = source.relnamespace
				WHERE source.oid = pg_catalog.to_regclass({parameter})
					AND (source.relkind = 'p' OR (source.relkind = 'r' AND NOT EXISTS (
						SELECT 1 FROM pg_catalog.pg_inherits WHERE inhparent = source.oid)))
				""";
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		return await reader.ReadAsync(cancellationToken) && !reader.IsDBNull(0) && !reader.IsDBNull(1)
			? (reader.GetString(0), reader.GetString(1), command.Connection!.Database)
			: null;
	}
}
