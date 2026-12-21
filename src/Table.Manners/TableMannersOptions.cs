namespace Table.Manners;

/// <summary>Controls access and capabilities for one mounted database workspace.</summary>
public sealed class TableMannersOptions
{
	/// <summary>Requires an authenticated ASP.NET Core user. Defaults to <see langword="true"/>.</summary>
	public bool RequireAuthorization { get; set; } = true;

	/// <summary>Uses this named ASP.NET Core authorization policy when authorization is required.</summary>
	public string? AuthorizationPolicy { get; set; }

	/// <summary>Allows users to execute SQL with the permissions of the configured database account.</summary>
	public bool AllowSql { get; set; }

	/// <summary>Allows insert, update, and delete operations from the table browser.</summary>
	public bool AllowWrites { get; set; }

	/// <summary>Includes database provider error details in API responses to authorized users.</summary>
	public bool IncludeDatabaseErrorDetails { get; set; }
}
