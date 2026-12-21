using LinqToDB;
using LinqToDB.Data;
using LinqToDB.DataProvider.SqlServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Table.Manners;

/// <summary>Mounts an embedded React database workspace and its API in ASP.NET Core.</summary>
public static class TableMannersEndpointRouteBuilderExtensions
{
	/// <summary>Mounts a SQL Server workspace at a URL path prefix.</summary>
	/// <param name="endpoints">The application or route group to add the workspace to.</param>
	/// <param name="prefix">The URL path prefix, such as <c>/admin/tables</c>.</param>
	/// <param name="connectionString">A server-side SQL Server connection string.</param>
	/// <param name="configure">Optional configuration for this mount.</param>
	/// <returns>The route group containing the application and API endpoints.</returns>
	public static RouteGroupBuilder MapTableManners(
		this IEndpointRouteBuilder endpoints,
		string prefix,
		string connectionString,
		Action<TableMannersOptions>? configure = null
	)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
		var options = new DataOptions().UseSqlServer(
			connectionString,
			SqlServerVersion.AutoDetect,
			SqlServerProvider.MicrosoftDataSqlClient
		);

		return endpoints.MapTableManners(prefix, _ => new DataConnection(options), configure);
	}

	/// <summary>Mounts a workspace that opens a LinqToDB connection for each database request.</summary>
	/// <param name="endpoints">The application or route group to add the workspace to.</param>
	/// <param name="prefix">The URL path prefix, such as <c>/admin/tables</c>.</param>
	/// <param name="connectionFactory">Creates a new connection using the request's services. Table.Manners disposes the connection.</param>
	/// <param name="configure">Optional configuration for this mount.</param>
	/// <returns>The route group containing the application and API endpoints.</returns>
	public static RouteGroupBuilder MapTableManners(
		this IEndpointRouteBuilder endpoints,
		string prefix,
		Func<IServiceProvider, DataConnection> connectionFactory,
		Action<TableMannersOptions>? configure = null
	)
	{
		ArgumentNullException.ThrowIfNull(endpoints);
		ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
		ArgumentNullException.ThrowIfNull(connectionFactory);

		prefix = prefix.Trim('/');
		if (prefix.Split('/').Any(segment => segment is "" or "." or ".."
			|| segment.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_' or '~'))))
		{
			throw new ArgumentException("Use a literal URL prefix below the application root.", nameof(prefix));
		}

		var options = new TableMannersOptions();
		configure?.Invoke(options);

		var group = endpoints.MapGroup("/" + prefix).WithTags("Table Manners");
		if (options.RequireAuthorization)
		{
			if (options.AuthorizationPolicy is { } policy)
				group.RequireAuthorization(policy);
			else
				group.RequireAuthorization();
		}

		var api = group.MapGroup("/api");
		api.AddEndpointFilter((context, next) =>
		{
			context.HttpContext.Response.Headers.CacheControl = "no-store";
			return next(context);
		});

		var workspace = new TableMannersApi(connectionFactory, options);
		api.MapGet("/options", workspace.GetOptions);
		api.MapGet("/schema", (Delegate)workspace.GetSchemaAsync);
		api.MapGet("/rows", workspace.GetRowsAsync);
		api.MapPost("/query", workspace.RunQueryAsync);
		api.MapPost("/rows", workspace.InsertRowAsync).Accepts<InsertRowRequest>("application/json");
		api.MapPatch("/rows", workspace.UpdateRowAsync).Accepts<UpdateRowRequest>("application/json");
		api.MapDelete("/rows", workspace.DeleteRowAsync).Accepts<DeleteRowRequest>("application/json");

		group.MapGet("/", (HttpContext context) => TableMannersAssets.GetIndex(context)).ExcludeFromDescription();
		group.MapGet("/favicon.svg", (HttpContext context) => TableMannersAssets.GetFavicon(context)).ExcludeFromDescription();
		group.MapGet("/assets/{file}", (string file, HttpContext context) => TableMannersAssets.GetAsset(context, file))
			.ExcludeFromDescription();
		return group;
	}
}
