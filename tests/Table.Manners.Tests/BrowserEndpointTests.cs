using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Table.Manners.Tests;

public sealed class BrowserEndpointTests
{
	private const string Mount = TableMannersTestHost.Mount;

	[Fact]
	public async Task MountsServeIndependentDatabasesUnderTheirOwnPrefixes()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();

		using var unmounted = await client.GetAsync("/api/schema", token);
		Assert.Equal(HttpStatusCode.NotFound, unmounted.StatusCode);
		using var redirect = await client.GetAsync($"/tenant{Mount}", token);
		Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
		Assert.Equal($"/tenant{Mount}/", redirect.Headers.Location?.OriginalString);
		using var page = await client.GetAsync($"/tenant{Mount}/", token);
		Assert.Equal(HttpStatusCode.OK, page.StatusCode);
		Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
		var html = await page.Content.ReadAsStringAsync(token);
		var script = Regex.Match(html, "src=\"(\\./assets/[^\"]+\\.js)\"");
		Assert.True(script.Success, "The script URL must resolve under the mount.");
		using var asset = await client.GetAsync(new Uri(page.RequestMessage!.RequestUri!, script.Groups[1].Value), token);
		Assert.Equal(HttpStatusCode.OK, asset.StatusCode);

		var eastSchema = await GetProductSchemaAsync(client, Mount, token);
		var westSchema = await GetProductSchemaAsync(client, "/other", token);
		var east = await GetRowsAsync(client, Mount, eastSchema, 0, 1, token);
		var west = await GetRowsAsync(client, "/other", westSchema, 0, 1, token);
		Assert.Equal("East notebook", Cell(east, 0, "label").GetString());
		Assert.Equal("West notebook", Cell(west, 0, "label").GetString());

		var eastOptions = await GetJsonAsync(client, $"{Mount}/api/options", token);
		var westOptions = await GetJsonAsync(client, "/other/api/options", token);
		Assert.True(eastOptions.GetProperty("allowSql").GetBoolean());
		Assert.True(eastOptions.GetProperty("allowWrites").GetBoolean());
		Assert.False(westOptions.GetProperty("allowSql").GetBoolean());
		Assert.False(westOptions.GetProperty("allowWrites").GetBoolean());
	}

	[Fact]
	public async Task AuthorizationProtectsThePageAndApi()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();

		using var defaultPage = await client.GetAsync("/default/", token);
		using var defaultApi = await client.GetAsync("/default/api/schema", token);
		Assert.Equal(HttpStatusCode.Unauthorized, defaultPage.StatusCode);
		Assert.Equal(HttpStatusCode.Unauthorized, defaultApi.StatusCode);

		client.DefaultRequestHeaders.Add("X-Test-User", "visitor");
		using var defaultAuthorized = await client.GetAsync("/default/api/schema", token);
		using var restricted = await client.GetAsync("/restricted/api/schema", token);
		Assert.Equal(HttpStatusCode.OK, defaultAuthorized.StatusCode);
		Assert.Equal(HttpStatusCode.Forbidden, restricted.StatusCode);

		client.DefaultRequestHeaders.Remove("X-Test-User");
		client.DefaultRequestHeaders.Add("X-Test-User", "admin");
		using var admin = await client.GetAsync("/restricted/api/schema", token);
		Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
	}

	[Fact]
	public async Task CommandsRequireOptInJsonAndTheSameOrigin()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();

		using var disabledQuery = await client.PostAsJsonAsync("/other/api/query", new { sql = "SELECT 1" }, token);
		var schema = await GetProductSchemaAsync(client, "/other", token);
		using var disabledWrite = await client.PostAsJsonAsync("/other/api/rows", new { schema, table = "products", values = new { label = "Tape" } }, token);
		Assert.Equal(HttpStatusCode.Forbidden, disabledQuery.StatusCode);
		Assert.Equal(HttpStatusCode.Forbidden, disabledWrite.StatusCode);

		using var plainText = new StringContent("""{"sql":"SELECT 1"}""", Encoding.UTF8, "text/plain");
		using var wrongType = await client.PostAsync($"{Mount}/api/query", plainText, token);
		Assert.Equal(HttpStatusCode.UnsupportedMediaType, wrongType.StatusCode);

		using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, $"{Mount}/api/query")
		{
			Content = JsonContent.Create(new { sql = "SELECT 1" }),
		};
		crossOrigin.Headers.Add("Origin", "https://another.example");
		using var denied = await client.SendAsync(crossOrigin, token);
		Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
	}

	[Fact]
	public async Task SchemaAndPaginationExposeColumnsTablesAndViews()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();

		var result = await GetJsonAsync(client, $"{Mount}/api/schema", token);
		Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("database").GetString()));
		var tables = result.GetProperty("tables");
		var products = Find(tables, "products");
		var catalog = Find(tables, "product_catalog");
		Assert.Equal("table", products.GetProperty("kind").GetString());
		Assert.Equal("view", catalog.GetProperty("kind").GetString());
		var columns = products.GetProperty("columns");
		Assert.True(Find(columns, "id").GetProperty("primaryKey").GetBoolean());
		Assert.False(Find(columns, "label").GetProperty("nullable").GetBoolean());
		Assert.True(Find(columns, "note").GetProperty("nullable").GetBoolean());

		var schema = products.GetProperty("schema").GetString() ?? "";
		var first = await GetRowsAsync(client, Mount, schema, 0, 2, token);
		var second = await GetRowsAsync(client, Mount, schema, 2, 2, token);
		Assert.Equal(2, first.GetProperty("rows").GetArrayLength());
		Assert.Single(second.GetProperty("rows").EnumerateArray());
		Assert.True(first.GetProperty("hasMore").GetBoolean());
		Assert.False(second.GetProperty("hasMore").GetBoolean());
		Assert.Equal(1, Cell(first, 0, "id").GetInt32());
		Assert.Equal(2, Cell(first, 1, "id").GetInt32());
		Assert.Equal(3, Cell(second, 0, "id").GetInt32());
	}

	[Fact]
	public async Task SqlReturnsNamedColumnsAndCellValues()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		var results = await QueryResultsAsync(client, Mount, "SELECT label AS product, note FROM products WHERE id = 1", token);
		var grid = Assert.Single(results.EnumerateArray());
		Assert.Equal("East notebook", Cell(grid, 0, "product").GetString());
		Assert.Equal(JsonValueKind.Null, Cell(grid, 0, "note").ValueKind);
		Assert.False(grid.GetProperty("truncated").GetBoolean());
	}

	[Fact]
	public async Task FilteredSqlMapsAliasedColumnsToTheOriginalRow()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		const string sql = """
			SELECT p.label AS item, p.id AS row_id, p.id + 10 AS calculated, p.label AS repeated_item
			FROM products AS p WHERE p.id = 2
			""";
		var results = await QueryResultsAsync(client, Mount, sql, token);
		var grid = Assert.Single(results.EnumerateArray());
		Assert.True(grid.TryGetProperty("editable", out var editable));
		Assert.Equal("main", editable.GetProperty("schema").GetString());
		Assert.Equal("products", editable.GetProperty("table").GetString());
		Assert.Equal(new string?[] { "label", "id", null, null }, editable.GetProperty("columns").EnumerateArray().Select(static column => column.GetString()));
		Assert.Equal(1, Assert.Single(editable.GetProperty("keyOrdinals").EnumerateArray()).GetInt32());
		Assert.Equal("East pencil", Cell(grid, 0, "item").GetString());

		await PatchQueryCellAsync(client, grid, 0, 0, "East colored pencils", token);

		var updated = Assert.Single((await QueryResultsAsync(client, Mount, sql, token)).EnumerateArray());
		Assert.Equal("East colored pencils", Cell(updated, 0, "item").GetString());
		Assert.Equal("East colored pencils", Cell(updated, 0, "repeated_item").GetString());
	}

	[Fact]
	public async Task SqlMapsAllPartsOfACompositeKeyInCatalogOrder()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		const string sql = "SELECT bin_code AS bin, quantity AS stock, product_id AS item_id FROM product_bins WHERE product_id = 2 ORDER BY bin_code";
		var grid = Assert.Single((await QueryResultsAsync(client, Mount, sql, token)).EnumerateArray());
		Assert.True(grid.TryGetProperty("editable", out var editable));
		Assert.Equal("product_bins", editable.GetProperty("table").GetString());
		Assert.Equal(new[] { "bin_code", "quantity", "product_id" }, editable.GetProperty("columns").EnumerateArray().Select(static column => column.GetString()));
		Assert.Equal(new[] { 2, 0 }, editable.GetProperty("keyOrdinals").EnumerateArray().Select(static ordinal => ordinal.GetInt32()));

		await PatchQueryCellAsync(client, grid, 1, 1, 20, token);

		var updated = Assert.Single((await QueryResultsAsync(client, Mount, sql, token)).EnumerateArray());
		Assert.Equal("A1", Cell(updated, 0, "bin").GetString());
		Assert.Equal(12, Cell(updated, 0, "stock").GetInt32());
		Assert.Equal("A2", Cell(updated, 1, "bin").GetString());
		Assert.Equal(20, Cell(updated, 1, "stock").GetInt32());
	}

	[Theory]
	[InlineData("SELECT p.id, p.label FROM products AS p JOIN products AS related ON related.id = p.id", 1)]
	[InlineData("SELECT id, label FROM (SELECT id, label FROM products) AS selected", 1)]
	[InlineData("SELECT id, label FROM product_catalog", 1)]
	[InlineData("SELECT label FROM products", 1)]
	[InlineData("SELECT product_id, quantity FROM product_bins", 1)]
	[InlineData("SELECT id, label FROM products WHERE id = 1; SELECT id, label FROM products WHERE id = 2", 2)]
	public async Task SqlOmitsEditingMetadataForIneligibleResults(string sql, int resultCount)
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		var results = await QueryResultsAsync(client, Mount, sql, token);
		Assert.Equal(resultCount, results.GetArrayLength());
		Assert.All(results.EnumerateArray(), grid => Assert.False(grid.TryGetProperty("editable", out _)));
	}

	[Fact]
	public async Task SqlOnlyMountDoesNotExposeInlineEditing()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		var mount = TableMannersTestHost.QueryOnlyMount;
		var results = await QueryResultsAsync(client, mount, "SELECT id, label FROM products WHERE id = 1", token);
		var grid = Assert.Single(results.EnumerateArray());
		Assert.Equal("East notebook", Cell(grid, 0, "label").GetString());
		Assert.False(grid.TryGetProperty("editable", out _));

		var schema = await GetProductSchemaAsync(client, mount, token);
		using var denied = await client.PatchAsJsonAsync(
			$"{mount}/api/rows",
			new { schema, table = "products", key = new { id = 1 }, values = new { label = "Tape" } },
			token);
		Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
	}

	[Fact]
	public async Task WritesInsertAndModifyOnlyTheSelectedRow()
	{
		var token = TestContext.Current.CancellationToken;
		await using var host = await TableMannersTestHost.StartAsync(token);
		using var client = host.CreateClient();
		var schema = await GetProductSchemaAsync(client, Mount, token);
		var path = $"{Mount}/api/rows";
		using var withoutKey = new HttpRequestMessage(HttpMethod.Delete, path)
		{
			Content = JsonContent.Create(new { schema, table = "products", key = new { } }),
		};
		using var rejected = await client.SendAsync(withoutKey, token);
		Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

		using var insert = await client.PostAsJsonAsync(path, new { schema, table = "products", values = new { label = "Tape" } }, token);
		await AssertSingleWriteAsync(insert, token);

		var inserted = await GetRowsAsync(client, Mount, schema, 3, 1, token);
		var id = Cell(inserted, 0, "id").GetInt32();
		Assert.Equal("Tape", Cell(inserted, 0, "label").GetString());
		using var patch = await client.PatchAsJsonAsync(path, new { schema, table = "products", key = new { id }, values = new { label = "Packing tape" } }, token);
		await AssertSingleWriteAsync(patch, token);
		var updated = await GetRowsAsync(client, Mount, schema, 3, 1, token);
		Assert.Equal("Packing tape", Cell(updated, 0, "label").GetString());

		using var delete = new HttpRequestMessage(HttpMethod.Delete, path)
		{
			Content = JsonContent.Create(new { schema, table = "products", key = new { id } }),
		};
		using var deleted = await client.SendAsync(delete, token);
		await AssertSingleWriteAsync(deleted, token);
		using var stale = await client.PatchAsJsonAsync(path, new { schema, table = "products", key = new { id }, values = new { label = "Tape" } }, token);
		Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

		var remaining = await GetRowsAsync(client, Mount, schema, 0, 50, token);
		Assert.Equal(3, remaining.GetProperty("rows").GetArrayLength());
		Assert.Equal("East notebook", Cell(remaining, 0, "label").GetString());
	}

	private static async Task AssertSingleWriteAsync(HttpResponseMessage response, CancellationToken token)
	{
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
		var result = await response.Content.ReadFromJsonAsync<JsonElement>(token);
		Assert.Equal(1, result.GetProperty("affectedRows").GetInt32());
	}

	private static async Task PatchQueryCellAsync(HttpClient client, JsonElement grid, int rowIndex, int columnIndex, object value, CancellationToken token)
	{
		var editable = grid.GetProperty("editable");
		var row = grid.GetProperty("rows")[rowIndex];
		var columns = editable.GetProperty("columns");
		var key = editable.GetProperty("keyOrdinals").EnumerateArray()
			.Select(static element => element.GetInt32())
			.ToDictionary(ordinal => columns[ordinal].GetString()!, ordinal => row[ordinal], StringComparer.Ordinal);
		using var patch = await client.PatchAsJsonAsync($"{Mount}/api/rows", new
		{
			schema = editable.GetProperty("schema").GetString(),
			table = editable.GetProperty("table").GetString(),
			key,
			values = new Dictionary<string, object>(StringComparer.Ordinal) { [columns[columnIndex].GetString()!] = value },
		}, token);
		await AssertSingleWriteAsync(patch, token);
	}

	private static async Task<JsonElement> QueryResultsAsync(HttpClient client, string mount, string sql, CancellationToken token)
	{
		using var response = await client.PostAsJsonAsync($"{mount}/api/query", new { sql }, token);
		response.EnsureSuccessStatusCode();
		var result = await response.Content.ReadFromJsonAsync<JsonElement>(token);
		return result.GetProperty("results");
	}

	private static async Task<string> GetProductSchemaAsync(HttpClient client, string mount, CancellationToken token)
	{
		var result = await GetJsonAsync(client, $"{mount}/api/schema", token);
		return Find(result.GetProperty("tables"), "products").GetProperty("schema").GetString() ?? "";
	}

	private static Task<JsonElement> GetRowsAsync(HttpClient client, string mount, string schema, int offset, int limit, CancellationToken token) =>
		GetJsonAsync(client, $"{mount}/api/rows?schema={Uri.EscapeDataString(schema)}&table=products&offset={offset}&limit={limit}", token);

	private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path, CancellationToken token)
	{
		using var response = await client.GetAsync(path, token);
		response.EnsureSuccessStatusCode();
		return await response.Content.ReadFromJsonAsync<JsonElement>(token);
	}

	private static JsonElement Find(JsonElement elements, string name) =>
		Assert.Single(elements.EnumerateArray(), element => element.GetProperty("name").GetString() == name);

	private static JsonElement Cell(JsonElement grid, int row, string column)
	{
		var columns = grid.GetProperty("columns").EnumerateArray().Select(static cell => cell.GetString()).ToArray();
		Assert.Contains(column, columns);
		return grid.GetProperty("rows")[row][Array.IndexOf(columns, column)];
	}
}
