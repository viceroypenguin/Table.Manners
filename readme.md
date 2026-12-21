# Table.Manners

Table.Manners is an embeddable database workspace for ASP.NET Core. It serves a React interface and a Web API together at a URL prefix, using a database connection configured by the host.

- Browse tables and views by schema and page through their rows.
- Keep several queries open with independent SQL text and results. The editor sits above the results grid in each tab.
- Edit rows directly in the grid. Table browsing also supports inline insertion and deletion.

Double-click an editable cell or choose **Edit row**. Press Enter to save or Escape to cancel. A query result supports editing when a single-table SELECT returns the complete primary key and the database provider can identify the source columns. Aliases can label those columns in the grid. Joins, views, aggregates, and batches with multiple statements produce read-only results.

## Mount the workspace

In an ASP.NET Core application with authentication and a `DatabaseOperators` authorization policy already configured, mount a SQL Server connection string:

```csharp
using Table.Manners;

var connectionString = builder.Configuration.GetConnectionString("Inventory")
    ?? throw new InvalidOperationException("Set ConnectionStrings:Inventory.");

app.MapTableManners("/admin/inventory", connectionString, options =>
{
    options.AuthorizationPolicy = "DatabaseOperators";
    options.AllowSql = true;
    options.AllowWrites = true;
});
```

Open `/admin/inventory/`. The mount works under an application path base and can be added to a route group. The returned group supports ASP.NET Core endpoint conventions.

For an existing LinqToDB configuration, pass a connection factory:

```csharp
using LinqToDB;
using LinqToDB.Data;
using Table.Manners;

var reportingOptions = new DataOptions().UsePostgreSQL(reportingConnectionString);
app.MapTableManners("/admin/reporting", _ => new DataConnection(reportingOptions), options =>
{
    options.AuthorizationPolicy = "DatabaseOperators";
});
```

The factory receives the current request's service provider and should return a fresh `DataConnection`. The workspace disposes it when the request finishes. Each mount can have its own factory, authorization policy, and capabilities. The connection string and connection factory stay on the server.

Authorization defaults to the application's default policy. Enable `AllowSql` to grant SQL console access and `AllowWrites` to enable grid editing. SQL runs with the database account's permissions and can perform writes independently of the grid setting. Use a read-only database account for a read-only console. `IncludeDatabaseErrorDetails` lets trusted operators see provider errors in the response. Provider details are disabled by default.

The workspace targets .NET 10 and .NET 11. The connection string overload uses Microsoft.Data.SqlClient. The connection factory supports SQL Server, PostgreSQL, and SQLite through their LinqToDB providers.

## API

Paths are relative to the mount. Write and query requests use JSON.

| Method | Path | Operation |
| --- | --- | --- |
| GET | `api/options` | Get the enabled workspace capabilities. |
| GET | `api/schema` | List schemas, tables, views, and column metadata. |
| GET | `api/rows?schema=dbo&table=Products&offset=0&limit=50` | Read a page of rows. |
| POST | `api/query` | Execute a body containing `{ "sql": "SELECT ..." }`. |
| POST | `api/rows` | Insert a row using `schema`, `table`, and `values`. |
| PATCH | `api/rows` | Update a row using `schema`, `table`, `key`, and `values`. |
| DELETE | `api/rows` | Delete a row using `schema`, `table`, and `key`. |

`key` is an object with a value for every primary-key column. Grid writes use database parameters. Views and tables without primary keys can be browsed. The query console runs one submitted SQL batch per request and displays up to 500 rows per result set.

When writes are enabled, an eligible result set includes an `editable` object. Its `schema` and `table` identify the source table. The `columns` array maps result ordinals to writable source-column names and primary-key names. Computed or generated values that are outside the key have `null` entries. `keyOrdinals` identifies the original row values to send with a keyed write.

## Run the demo

Install the .NET 11 SDK, .NET 10 runtime, and Node.js 24. The demo creates a local SQLite database with sample product, customer, and order data.

```sh
dotnet run --project samples/Table.Manners.Demo
```

Open the address printed by the sample and go to `/tables/`. The demo enables SQL execution and editing on loopback with sample data.

```sh
dotnet build -c Release
dotnet test -c Release --no-build
dotnet pack src/Table.Manners -c Release --no-build -o artifacts
```

The build restores the React dependencies with `npm ci`, builds the client, and embeds the resulting assets in the assembly. Consumers of the NuGet package only need ASP.NET Core.
