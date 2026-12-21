using System.Text;

namespace Table.Manners;

// A narrow recognizer for SELECTs whose result rows keep the source table's identity.
// SQL outside this subset is still sent to the database through the regular query path.
internal sealed record EditableSelect(string? Schema, string Table, string?[]? Projection)
{
	public static EditableSelect? Parse(string sql, string provider)
	{
		if (provider == "unknown" || Tokenize(sql, provider) is not { } tokens)
			return null;
		var position = 0;
		if (!Consume(tokens, ref position, "SELECT") || At(tokens, position, "DISTINCT"))
			return null;
		_ = Consume(tokens, ref position, "ALL");
		if (provider == "sqlserver" && Consume(tokens, ref position, "TOP"))
		{
			var parenthesized = Consume(tokens, ref position, "(");
			if (!ConsumeInteger(tokens, ref position) || (parenthesized && !Consume(tokens, ref position, ")")))
				return null;
		}

		var projections = new List<string?>();
		var star = false;
		while (position < tokens.Count)
		{
			var end = FindEnd(tokens, position, ",", "FROM");
			var item = tokens.GetRange(position, end - position);
			if (!TryProjection(item, provider, out var column, out var isStar) || (isStar && projections.Count > 0) || star)
				return null;
			star = isStar;
			projections.Add(column);
			position = end;
			if (!Consume(tokens, ref position, ","))
				break;
		}

		if (projections.Count == 0 || !Consume(tokens, ref position, "FROM") || !ConsumeName(tokens, ref position, provider, out var table))
			return null;
		string? schema = null;
		if (Consume(tokens, ref position, "."))
		{
			schema = table;
			if (!ConsumeName(tokens, ref position, provider, out table))
				return null;
		}

		if (Consume(tokens, ref position, "AS"))
		{
			if (!ConsumeName(tokens, ref position, provider, out _))
				return null;
		}
		else if (!IsClause(tokens, position))
		{
			_ = ConsumeName(tokens, ref position, provider, out _);
		}

		return ConsumeClauses(tokens, position) ? new(schema, table, star ? null : projections.ToArray()) : null;
	}

	private static bool TryProjection(List<Token> item, string provider, out string? column, out bool star)
	{
		column = null;
		star = false;
		if (item.Count == 0)
			return false;
		var alias = FindEnd(item, 0, "AS");
		if (alias < item.Count)
		{
			if (alias == 0 || alias + 2 != item.Count || !item[alias + 1].IsName)
				return false;
			item.RemoveRange(alias, 2);
		}

		var position = 0;
		if (Consume(item, ref position, "*"))
			return star = position == item.Count;
		position = 0;
		if (ConsumeName(item, ref position, provider, out var name) && !item[0].IsLiteral)
		{
			while (Consume(item, ref position, "."))
			{
				if (Consume(item, ref position, "*"))
					return star = position == item.Count;
				if (!ConsumeName(item, ref position, provider, out name))
					return false;
			}
			if (position == item.Count || position == item.Count - 1 && item[^1].IsName)
			{
				column = name;
				return true;
			}
		}

		if (IsScalarExpression(item, 0, item.Count))
			return true;
		return item[^1].IsName && IsScalarExpression(item, 0, item.Count - 1);
	}

	private static bool ConsumeClauses(List<Token> tokens, int position)
	{
		if (Consume(tokens, ref position, "WHERE"))
		{
			var end = FindEnd(tokens, position, "ORDER", "LIMIT", "OFFSET", "FETCH");
			if (!IsScalarExpression(tokens, position, end))
				return false;
			position = end;
		}
		if (Consume(tokens, ref position, "ORDER"))
		{
			if (!Consume(tokens, ref position, "BY"))
				return false;
			do
			{
				var end = FindEnd(tokens, position, ",", "LIMIT", "OFFSET", "FETCH");
				var expressionEnd = end;
				if (At(tokens, expressionEnd - 2, "NULLS") && (At(tokens, expressionEnd - 1, "FIRST") || At(tokens, expressionEnd - 1, "LAST")))
					expressionEnd -= 2;
				if (At(tokens, expressionEnd - 1, "ASC") || At(tokens, expressionEnd - 1, "DESC"))
					expressionEnd--;
				if (!IsScalarExpression(tokens, position, expressionEnd))
					return false;
				position = end;
			}
			while (Consume(tokens, ref position, ","));
		}
		if (Consume(tokens, ref position, "LIMIT"))
		{
			if (!ConsumeInteger(tokens, ref position) && !Consume(tokens, ref position, "ALL"))
				return false;
			if (Consume(tokens, ref position, ",") && !ConsumeInteger(tokens, ref position))
				return false;
		}
		if (Consume(tokens, ref position, "OFFSET"))
		{
			if (!ConsumeInteger(tokens, ref position))
				return false;
			_ = Consume(tokens, ref position, "ROWS") || Consume(tokens, ref position, "ROW");
		}
		if (Consume(tokens, ref position, "FETCH"))
		{
			if (!(Consume(tokens, ref position, "NEXT") || Consume(tokens, ref position, "FIRST"))
				|| !ConsumeInteger(tokens, ref position) || !(Consume(tokens, ref position, "ROWS") || Consume(tokens, ref position, "ROW"))
				|| !Consume(tokens, ref position, "ONLY"))
				return false;
		}
		return position == tokens.Count;
	}

	private static bool IsScalarExpression(List<Token> tokens, int start, int end)
	{
		var depth = 0;
		var operand = true;
		for (var position = start; position < end; position++)
		{
			var token = tokens[position];
			if (operand)
			{
				if (token.Is("("))
				{
					depth++;
					continue;
				}
				if (token.Is("+") || token.Is("-") || token.Is("~") || token.Is("NOT"))
					continue;
				if ((!token.IsName && !token.IsLiteral) || token.Is("SELECT") || token.Is("WITH"))
					return false;
				while (position + 2 < end && tokens[position + 1].Is(".") && tokens[position + 2].IsName)
					position += 2;
				operand = false;
			}
			else if (token.Is(")"))
			{
				if (--depth < 0)
					return false;
			}
			else if (token.Is("NOT") && (At(tokens, position + 1, "IN") || At(tokens, position + 1, "LIKE") || At(tokens, position + 1, "BETWEEN")))
			{
				continue;
			}
			else if (token.Kind == TokenKind.Operator || token.Is("AND") || token.Is("OR") || token.Is("IS")
				|| token.Is("IN") || token.Is("LIKE") || token.Is("ILIKE") || token.Is("BETWEEN") || (depth > 0 && token.Is(",")))
			{
				operand = true;
			}
			else
			{
				return false;
			}
		}
		return !operand && depth == 0;
	}

	private static int FindEnd(List<Token> tokens, int start, params string[] stops)
	{
		var depth = 0;
		for (var position = start; position < tokens.Count; position++)
		{
			var token = tokens[position];
			if (depth == 0 && stops.Any(token.Is))
				return position;
			if (token.Is("("))
				depth++;
			else if (token.Is(")"))
				depth--;
		}
		return tokens.Count;
	}

	private static bool IsClause(List<Token> tokens, int position) =>
		At(tokens, position, "WHERE") || At(tokens, position, "ORDER") || At(tokens, position, "LIMIT")
		|| At(tokens, position, "OFFSET") || At(tokens, position, "FETCH");

	private static bool ConsumeName(List<Token> tokens, ref int position, string provider, out string name)
	{
		name = "";
		if (position >= tokens.Count || !tokens[position].IsName)
			return false;
		var token = tokens[position++];
		name = provider == "postgresql" && token.Kind == TokenKind.Word
			? string.Concat(token.Value.Select(static character => char.IsAsciiLetterUpper(character) ? char.ToLowerInvariant(character) : character))
			: token.Value;
		return true;
	}

	private static bool ConsumeInteger(List<Token> tokens, ref int position)
	{
		if (position >= tokens.Count || tokens[position].Kind != TokenKind.Number || !tokens[position].Value.All(char.IsAsciiDigit))
			return false;
		position++;
		return true;
	}

	private static bool Consume(List<Token> tokens, ref int position, string value)
	{
		if (!At(tokens, position, value))
			return false;
		position++;
		return true;
	}

	private static bool At(List<Token> tokens, int position, string value) =>
		position >= 0 && position < tokens.Count && tokens[position].Is(value);

	private static List<Token>? Tokenize(string sql, string provider)
	{
		var tokens = new List<Token>();
		var position = 0;
		var ended = false;
		while (position < sql.Length)
		{
			var character = sql[position];
			if (char.IsWhiteSpace(character))
			{
				position++;
				continue;
			}
			if (sql.AsSpan(position).StartsWith("--", StringComparison.Ordinal))
			{
				while (position < sql.Length && sql[position] is not ('\r' or '\n'))
					position++;
				continue;
			}
			if (sql.AsSpan(position).StartsWith("/*", StringComparison.Ordinal))
			{
				var end = sql.IndexOf("*/", position + 2, StringComparison.Ordinal);
				if (end < 0 || sql.AsSpan(position + 2, end - position - 2).Contains("/*", StringComparison.Ordinal))
					return null;
				position = end + 2;
				continue;
			}
			if (ended || character == '\0')
				return null;
			if (character == ';')
			{
				ended = true;
				position++;
				continue;
			}
			if (character is '\'' or '"' || (character == '[' && provider != "postgresql") || (character == '`' && provider == "sqlite"))
			{
				if (!ReadQuoted(sql, ref position, character, out var value))
					return null;
				tokens.Add(new(character == '\'' ? TokenKind.Literal : TokenKind.Identifier, value));
				continue;
			}
			if (char.IsAsciiDigit(character))
			{
				var start = position++;
				while (position < sql.Length && (char.IsAsciiDigit(sql[position]) || sql[position] == '.'))
					position++;
				tokens.Add(new(TokenKind.Number, sql[start..position]));
				continue;
			}
			if (char.IsLetter(character) || character == '_')
			{
				var start = position++;
				while (position < sql.Length && (char.IsLetterOrDigit(sql[position]) || sql[position] is '_' or '$'))
					position++;
				tokens.Add(new(TokenKind.Word, sql[start..position]));
				continue;
			}
			if (character is '+' or '-' or '*' or '/' or '%' or '=' or '<' or '>' or '!' or '|' or '&' or '~' or '^')
			{
				var start = position++;
				if (position < sql.Length && sql.AsSpan(start, 2) is "<=" or ">=" or "<>" or "!=" or "==" or "||" or "<<" or ">>")
					position++;
				tokens.Add(new(TokenKind.Operator, sql[start..position]));
				continue;
			}
			if (character is '(' or ')' or ',' or '.')
			{
				tokens.Add(new(TokenKind.Punctuation, character.ToString()));
				position++;
				continue;
			}
			return null;
		}
		return tokens;
	}

	private static bool ReadQuoted(string sql, ref int position, char opener, out string value)
	{
		var closer = opener == '[' ? ']' : opener;
		value = "";
		var result = new StringBuilder();
		while (++position < sql.Length)
		{
			var character = sql[position];
			if (character is '\0' or '\\')
				return false;
			if (character == closer)
			{
				if (++position == sql.Length || sql[position] != closer)
				{
					value = result.ToString();
					return true;
				}
			}
			result.Append(character);
		}
		return false;
	}

	private enum TokenKind { Word, Identifier, Literal, Number, Operator, Punctuation }

	private readonly record struct Token(TokenKind Kind, string Value)
	{
		public bool IsName => Kind is TokenKind.Word or TokenKind.Identifier;
		public bool IsLiteral => Kind is TokenKind.Literal or TokenKind.Number || Is("NULL") || Is("TRUE") || Is("FALSE");
		public bool Is(string value) => Kind is not (TokenKind.Literal or TokenKind.Identifier) && string.Equals(Value, value, StringComparison.OrdinalIgnoreCase);
	}
}
