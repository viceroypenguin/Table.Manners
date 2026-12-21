using System.Text.Json;
using System.Text.Json.Serialization;

namespace Table.Manners;

internal sealed record DatabaseSchema(string Database, string Provider, IReadOnlyList<DatabaseTable> Tables);
internal sealed record DatabaseTable(string Schema, string Name, string Kind, IReadOnlyList<DatabaseColumn> Columns);
internal sealed record DatabaseColumn(string Name, string DataType, bool Nullable, bool PrimaryKey, bool Generated);

internal sealed record RowPage(string[] Columns, IReadOnlyList<object?[]> Rows, bool HasMore);
internal sealed record QueryGrid(string[] Columns, IReadOnlyList<object?[]> Rows, bool Truncated)
{
	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public EditableQueryGrid? Editable { get; init; }
}

internal sealed record EditableQueryGrid(string Schema, string Table, string?[] Columns, int[] KeyOrdinals);
internal sealed record QueryResponse(IReadOnlyList<QueryGrid> Results, int AffectedRows);
internal sealed record WriteResponse(int AffectedRows);

internal sealed record InsertRowRequest(string? Schema, string Table, Dictionary<string, JsonElement> Values);
internal sealed record UpdateRowRequest(string? Schema, string Table, Dictionary<string, JsonElement> Key, Dictionary<string, JsonElement> Values);
internal sealed record DeleteRowRequest(string? Schema, string Table, Dictionary<string, JsonElement> Key);

internal sealed class RowWriteConflictException(string message) : InvalidOperationException(message);
