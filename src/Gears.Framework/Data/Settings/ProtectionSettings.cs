using System.ComponentModel.DataAnnotations;

namespace Gears.Data;

/// <summary>
/// Guards that stop a data source builder from destroying data, typically used when connecting
/// to an existing database (see <see cref="DataSourceMode.ExistingDatabase"/>).
/// </summary>
public class ProtectionSettings
{
    /// <summary>
    /// When <see langword="true"/>, the builder never drops the database.
    /// </summary>
    [Display(GroupName = "Protection", Name = "Never delete database", Description = "Prevent the builder from ever dropping the database.")]
    public bool NeverDeleteDatabase { get; set; }

    /// <summary>
    /// Schemas the builder must never drop or modify. Only meaningful for providers that support
    /// schemas (see <see cref="DataSourceProviderCapabilities.SupportsSchemas"/>).
    /// </summary>
    [Display(GroupName = "Protection", Name = "Protected schemas", Description = "Schemas the builder must never drop or modify.")]
    public List<string> ProtectedSchemas { get; set; } = [];
}
