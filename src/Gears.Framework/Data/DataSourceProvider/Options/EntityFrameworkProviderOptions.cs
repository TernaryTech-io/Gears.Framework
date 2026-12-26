using Microsoft.EntityFrameworkCore;

namespace Gears.Data;

/// <summary>
/// Provider options for Entity Framework Core data sources: database settings plus the action
/// that configures a <see cref="DbContextOptionsBuilder"/> from them (e.g. calling <c>UseSqlServer</c>).
/// </summary>
public class EntityFrameworkProviderOptions : EntityFrameworkProviderOptions<DbContextOptionsBuilder>
{
}

/// <summary>
/// Provider options pairing database settings with an action that configures a provider-specific
/// options object.
/// </summary>
/// <typeparam name="TOptions">The provider's options object the settings are applied to.</typeparam>
public class EntityFrameworkProviderOptions<TOptions> : DataSourceProviderOptions<DatabaseSettings, TOptions>
    where TOptions : notnull
{
}
