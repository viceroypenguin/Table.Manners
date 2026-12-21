using System.Data.Common;
using System.Data.SqlTypes;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using LinqToDB.SchemaProvider;

namespace Table.Manners;

internal static class DatabaseValues
{
	private const long MaxSafeInteger = 9_007_199_254_740_991;

	public static object? ReadCell(DbDataReader reader, int ordinal, bool isSqlServer)
	{
		// SQL Server decimal values can have higher precision than System.Decimal.
		var value = isSqlServer && reader.GetFieldType(ordinal) == typeof(decimal)
			? reader.GetProviderSpecificValue(ordinal) : reader.GetValue(ordinal);

		return value switch
		{
			DBNull => null,
			long integer when integer is < -MaxSafeInteger or > MaxSafeInteger => integer.ToString(CultureInfo.InvariantCulture),
			ulong integer when integer > MaxSafeInteger => integer.ToString(CultureInfo.InvariantCulture),
			decimal number => number.ToString(CultureInfo.InvariantCulture),
			SqlDecimal number => number.IsNull ? null : number.ToString(),
			SqlMoney number => number.IsNull ? null : number.Value.ToString(CultureInfo.InvariantCulture),
			BigInteger number => number.ToString(CultureInfo.InvariantCulture),
			float number when !float.IsFinite(number) => number.ToString(CultureInfo.InvariantCulture),
			double number when !double.IsFinite(number) => number.ToString(CultureInfo.InvariantCulture),
			bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or string => value,
			DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
			DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
			DateOnly date => date.ToString("O", CultureInfo.InvariantCulture),
			TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
			TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
			byte[] bytes => Convert.ToBase64String(bytes),
			JsonDocument json => json.RootElement.GetRawText(),
			JsonElement json => json.GetRawText(),
			_ => Convert.ToString(value, CultureInfo.InvariantCulture),
		};
	}

	public static object? ToParameter(ColumnSchema column, JsonElement value, bool isSqlServer)
	{
		if (value.ValueKind == JsonValueKind.Null)
			return null;
		if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
			throw new ArgumentException($"Column '{column.ColumnName}' requires a string, number, boolean, or null.", nameof(value));

		var type = column.SystemType ?? typeof(object);
		type = Nullable.GetUnderlyingType(type) ?? type;
		var text = value.ToString();
		try
		{
			if (type == typeof(Guid))
				return Guid.Parse(text);
			if (type == typeof(DateTime))
				return DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
			if (type == typeof(DateTimeOffset))
				return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
			if (type == typeof(DateOnly))
				return DateOnly.Parse(text, CultureInfo.InvariantCulture);
			if (type == typeof(TimeOnly))
				return TimeOnly.Parse(text, CultureInfo.InvariantCulture);
			if (type == typeof(TimeSpan))
				return TimeSpan.Parse(text, CultureInfo.InvariantCulture);
			if (type == typeof(byte[]))
				return Convert.FromBase64String(text);
			if (type == typeof(decimal) && isSqlServer && column.Precision > 28)
				return SqlDecimal.Parse(text);
			if (type == typeof(decimal))
				return decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
			if (type == typeof(BigInteger))
				return BigInteger.Parse(text, CultureInfo.InvariantCulture);
			if (type == typeof(char))
				return text.Length == 1 ? text : throw new FormatException("A character column requires exactly one character.");
			if (type == typeof(bool) && text is "0" or "1")
				return text == "1";
			if (type == typeof(JsonDocument) || type == typeof(JsonElement) || type == typeof(object))
			{
				return value.ValueKind switch
				{
					JsonValueKind.True => true,
					JsonValueKind.False => false,
					JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
					JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
					JsonValueKind.Number => value.GetDouble(),
					_ => text,
				};
			}
			return Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
		}
		catch (Exception exception) when (exception is FormatException or OverflowException or InvalidCastException or SqlTypeException)
		{
			throw new ArgumentException($"Value for column '{column.ColumnName}' does not fit its database type.", nameof(value), exception);
		}
	}
}
