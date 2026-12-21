using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;

namespace Table.Manners;

internal static class TableMannersAssets
{
	private const string ResourcePrefix = "TableManners.Client.";
	private static readonly FileExtensionContentTypeProvider ContentTypes = new();

	internal static IResult GetIndex(HttpContext context)
	{
		var path = context.Request.Path;
		if (path.Value is not { Length: > 0 } value || value[^1] != '/')
		{
			var location = context.Request.PathBase.Add(path).ToUriComponent() + "/" + context.Request.QueryString;
			return Results.LocalRedirect(location);
		}

		context.Response.Headers.ContentSecurityPolicy =
			"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
			+ "object-src 'none'; frame-ancestors 'self'; base-uri 'self'; form-action 'none'";
		context.Response.Headers["Referrer-Policy"] = "same-origin";

		return GetResource(context, "index.html", "text/html; charset=utf-8", "no-store");
	}

	internal static IResult GetFavicon(HttpContext context) =>
		GetResource(context, "favicon.svg", "image/svg+xml", "private, max-age=3600");

	internal static IResult GetAsset(HttpContext context, string file)
	{
		if (file.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '_'))
			|| !ContentTypes.TryGetContentType(file, out var contentType))
		{
			return Results.NotFound();
		}

		return GetResource(context, "assets." + file, contentType, "private, max-age=31536000, immutable");
	}

	private static IResult GetResource(HttpContext context, string name, string contentType, string cacheControl)
	{
		var stream = typeof(TableMannersAssets).Assembly.GetManifestResourceStream(ResourcePrefix + name);
		if (stream is null)
			return Results.NotFound();

		context.Response.Headers.CacheControl = cacheControl;
		context.Response.Headers.XContentTypeOptions = "nosniff";
		return Results.Stream(stream, contentType);
	}
}
