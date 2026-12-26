using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// Entity Framework Core migration and script-export settings. Only used by providers that
/// support migrations (see <see cref="DataSourceProviderCapabilities.SupportsMigrations"/>).
/// </summary>
public class MigrationSettings
{
    /// <summary>
    /// Build the store through EF Core migrations instead of creating it directly.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Use migrations", Description = "Create and update the database through EF Core migrations.")]
    public bool Enabled { get; set; }

    /// <summary>
    /// The folder migrations are scaffolded into.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Migrations folder", Description = "Folder migrations are scaffolded into.")]
    /// <remarks>
    /// A fully qualified path is used as given and created when missing. A relative one means the
    /// running project's folder, with migrations in its <c>Migrations</c> subfolder.
    /// </remarks>
    public string Folder { get; set; } = "migrations\\";

    /// <summary>
    /// The assembly (and root namespace) migrations belong to. Defaults to the entry assembly.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Migrations assembly", Description = "Assembly the migrations live in. Defaults to the application's entry assembly.")]
    public string? Assembly { get; set; }

    /// <summary>
    /// Also write generated create and migration scripts to <see cref="ScriptsDirectory"/>.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Export scripts", Description = "Write generated SQL scripts to the scripts directory.")]
    public bool ExportScripts { get; set; }

    /// <summary>
    /// The folder generated scripts are written to.
    /// </summary>
    [Display(GroupName = "Migrations", Name = "Scripts directory", Description = "Folder generated SQL scripts are written to.")]
    public string ScriptsDirectory { get; set; } = "db-scripts\\";
}
