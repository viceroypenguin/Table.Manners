using LinqToDB;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using Microsoft.Data.Sqlite;
using Table.Manners;
using Table.Manners.Demo;

var builder = WebApplication.CreateBuilder(args);
if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
	builder.WebHost.UseUrls("http://127.0.0.1:5208");

SQLitePCL.Batteries_V2.Init();
var databasePath = builder.Configuration["Demo:DatabasePath"]
	?? Path.Combine(AppContext.BaseDirectory, "northstar-supply.db");
var connectionString = new SqliteConnectionStringBuilder
{
	DataSource = databasePath,
	ForeignKeys = true,
}.ToString();

await DemoDatabase.InitializeAsync(connectionString);

var app = builder.Build();
var dataOptions = new DataOptions().UseSQLite(connectionString, SQLiteProvider.Microsoft);
app.MapGet("/", () => Results.Redirect("/tables/"));
app.MapTableManners("/tables", _ => new DataConnection(dataOptions), options =>
{
	options.RequireAuthorization = false;
	options.AllowSql = app.Environment.IsDevelopment();
	options.AllowWrites = app.Environment.IsDevelopment();
	options.IncludeDatabaseErrorDetails = app.Environment.IsDevelopment();
});

await app.RunAsync();
