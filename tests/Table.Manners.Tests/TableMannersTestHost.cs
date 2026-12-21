using System.Security.Claims;
using System.Text.Encodings.Web;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Table.Manners.Tests;

internal sealed class TableMannersTestHost(WebApplication app, DirectoryInfo directory) : IAsyncDisposable
{
	internal const string Mount = "/admin/tables";
	internal const string QueryOnlyMount = "/query-only";

	static TableMannersTestHost() => SQLitePCL.Batteries_V2.Init();

	internal HttpClient CreateClient() => app.GetTestClient();

	internal static async Task<TableMannersTestHost> StartAsync(CancellationToken cancellationToken)
	{
		var directory = Directory.CreateTempSubdirectory("table-manners-");
		WebApplication? app = null;
		try
		{
			var primary = await CreateDatabaseAsync(directory, "primary", "East", cancellationToken);
			var secondary = await CreateDatabaseAsync(directory, "secondary", "West", cancellationToken);

			var builder = WebApplication.CreateBuilder();
			builder.WebHost.UseTestServer();
			builder.Services.AddAuthentication("Test")
				.AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { });
			builder.Services.AddAuthorization(options =>
				options.AddPolicy("Admin", policy => policy.RequireRole("Administrator")));

			app = builder.Build();
			app.UsePathBase("/tenant");
			app.UseRouting();
			app.UseAuthentication();
			app.UseAuthorization();
			app.MapTableManners(Mount, _ => OpenDatabase(primary), options =>
			{
				options.RequireAuthorization = false;
				options.AllowSql = true;
				options.AllowWrites = true;
			});
			app.MapTableManners(QueryOnlyMount, _ => OpenDatabase(primary), options =>
			{
				options.RequireAuthorization = false;
				options.AllowSql = true;
			});
			app.MapTableManners("/other", _ => OpenDatabase(secondary), options => options.RequireAuthorization = false);
			app.MapTableManners("/restricted", _ => OpenDatabase(primary), options => options.AuthorizationPolicy = "Admin");
			app.MapTableManners("/default", _ => OpenDatabase(primary));

			await app.StartAsync(cancellationToken);
			return new(app, directory);
		}
		catch
		{
			if (app is not null)
				await app.DisposeAsync();
			directory.Delete(recursive: true);
			throw;
		}
	}

	public async ValueTask DisposeAsync()
	{
		await app.DisposeAsync();
		directory.Delete(recursive: true);
	}

	private static DataConnection OpenDatabase(string connectionString) =>
		new(new DataOptions().UseSQLite(connectionString, SQLiteProvider.Microsoft));

	private static async Task<string> CreateDatabaseAsync(
		DirectoryInfo directory,
		string fileName,
		string place,
		CancellationToken cancellationToken)
	{
		var connectionString = new SqliteConnectionStringBuilder
		{
			DataSource = Path.Combine(directory.FullName, $"{fileName}.db"),
			Pooling = false,
		}.ToString();

		await using var connection = new SqliteConnection(connectionString);
		await connection.OpenAsync(cancellationToken);
		await using var command = connection.CreateCommand();
		command.CommandText = """
			CREATE TABLE products (
				id INTEGER PRIMARY KEY AUTOINCREMENT,
				label TEXT NOT NULL,
				note TEXT
			);
			CREATE VIEW product_catalog AS SELECT id, label FROM products;
			CREATE TABLE product_bins (
				product_id INTEGER NOT NULL REFERENCES products(id),
				bin_code TEXT NOT NULL,
				quantity INTEGER NOT NULL,
				PRIMARY KEY (product_id, bin_code)
			);
			INSERT INTO products (label, note) VALUES
				($place || ' notebook', NULL),
				($place || ' pencil', 'Box of twelve'),
				($place || ' ruler', NULL);
			INSERT INTO product_bins (product_id, bin_code, quantity) VALUES (2, 'A1', 12), (2, 'A2', 8);
			""";
		command.Parameters.AddWithValue("$place", place);
		await command.ExecuteNonQueryAsync(cancellationToken);
		return connectionString;
	}

	private sealed class TestAuthenticationHandler(
		IOptionsMonitor<AuthenticationSchemeOptions> options,
		ILoggerFactory logger,
		UrlEncoder encoder
	) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
	{
		protected override Task<AuthenticateResult> HandleAuthenticateAsync()
		{
			var user = Request.Headers["X-Test-User"].ToString();
			if (user.Length == 0)
				return Task.FromResult(AuthenticateResult.NoResult());

			var identity = new ClaimsIdentity(
				[new Claim(ClaimTypes.Name, user), new Claim(ClaimTypes.Role, user == "admin" ? "Administrator" : "Visitor")],
				Scheme.Name);
			return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
		}
	}
}
