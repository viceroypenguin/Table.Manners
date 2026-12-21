using System.Data.Common;
using System.Text.Json;
using LinqToDB.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Table.Manners;

internal sealed class TableMannersApi(
	Func<IServiceProvider, DataConnection> connectionFactory,
	TableMannersOptions options
)
{
	public IResult GetOptions() => Results.Json(new
	{
		options.AllowSql,
		options.AllowWrites,
	}, JsonSerializerOptions.Web);

	public Task<IResult> GetSchemaAsync(HttpContext context) =>
		RunAsync(context, static (workspace, token) => workspace.GetSchemaAsync(token));

	public Task<IResult> GetRowsAsync(HttpContext context, string? schema, string table, int? offset, int? limit) =>
		RunAsync(context, (workspace, token) => workspace.GetRowsAsync(schema, table, offset ?? 0, limit ?? 50, token));

	public Task<IResult> RunQueryAsync(HttpContext context, QueryRequest request) =>
		IsAllowed(context, options.AllowSql, "SQL execution")
			?? RunAsync(context, (workspace, token) => workspace.QueryAsync(request.Sql, token, allowWrites: options.AllowWrites));

	public Task<IResult> InsertRowAsync(HttpContext context, InsertRowRequest request) =>
		IsAllowed(context, options.AllowWrites, "Row editing")
			?? RunAsync(context, (workspace, token) => workspace.InsertAsync(request, token));

	public Task<IResult> UpdateRowAsync(HttpContext context, UpdateRowRequest request) =>
		IsAllowed(context, options.AllowWrites, "Row editing")
			?? RunAsync(context, (workspace, token) => workspace.UpdateAsync(request, token));

	public Task<IResult> DeleteRowAsync(HttpContext context, [FromBody] DeleteRowRequest request) =>
		IsAllowed(context, options.AllowWrites, "Row editing")
			?? RunAsync(context, (workspace, token) => workspace.DeleteAsync(request, token));

	private static Task<IResult>? IsAllowed(HttpContext context, bool enabled, string operation)
	{
		if (!enabled)
			return Task.FromResult(Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: operation + " is disabled"));

		if (context.Request.Headers.Origin is { Count: > 0 } origin
			&& (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var source)
				|| !Uri.TryCreate(context.Request.Scheme + "://" + context.Request.Host.ToUriComponent(), UriKind.Absolute, out var target)
				|| Uri.Compare(source, target, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) != 0))
		{
			return Task.FromResult(Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Cross-origin requests are disabled"));
		}

		return null;
	}

	private async Task<IResult> RunAsync<T>(
		HttpContext context,
		Func<DatabaseWorkspace, CancellationToken, Task<T>> operation
	)
	{
		try
		{
			await using var connection = connectionFactory(context.RequestServices);
			var result = await operation(new DatabaseWorkspace(connection), context.RequestAborted);
			return result is WriteResponse { AffectedRows: 0 }
				? Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "The row no longer exists")
				: Results.Json(result, JsonSerializerOptions.Web);
		}
		catch (RowWriteConflictException exception)
		{
			return Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "The row change could not be applied", detail: exception.Message);
		}
		catch (ArgumentException exception)
		{
			return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid request", detail: exception.Message);
		}
		catch (KeyNotFoundException exception)
		{
			return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Table or view unavailable", detail: exception.Message);
		}
		catch (NotSupportedException exception)
		{
			return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Operation unavailable", detail: exception.Message);
		}
		catch (DbException exception) when (!context.RequestAborted.IsCancellationRequested)
		{
			var logger = context.RequestServices.GetRequiredService<ILogger<TableMannersApi>>();
			logger.LogWarning("Table Manners database request failed with provider error {ErrorType}", exception.GetType().Name);
			return Results.Problem(
				statusCode: StatusCodes.Status422UnprocessableEntity,
				title: "The database could not complete the operation",
				detail: options.IncludeDatabaseErrorDetails ? exception.Message : null
			);
		}
	}
}

internal sealed record QueryRequest(string Sql);
