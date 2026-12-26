using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Gears.Data.Api.Controllers;

namespace Gears.Data.Api;

/// <summary>
/// Registration for the dynamic data API (<see cref="DynamicController"/>) and the builder API
/// (<see cref="BuilderController"/>).
/// </summary>
public static class TernaryDataApiExtensions
{
    /// <summary>
    /// Adds <see cref="DynamicController"/> to MVC, configures JSON for <see cref="Key"/> and
    /// <see cref="IRecord.TimeStamp"/>, and registers an <see cref="IDataSourceProviderResolver"/>
    /// unless one is already registered. The default resolver uses a registered
    /// <see cref="DataSourceProviderResolver"/> if there is one, otherwise it is built from every
    /// data source registered through <c>UseXDataSource</c>. <see cref="BuilderController"/> is left
    /// out unless <see cref="AddTernaryDataBuilderApi"/> is called. Calling this more than once has
    /// no further effect.
    /// </summary>
    /// <param name="builder">The MVC builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IMvcBuilder AddTernaryDataApi(this IMvcBuilder builder)
    {
        if (builder.PartManager.FeatureProviders.OfType<BuilderControllerSwitch>().Any())
            return builder;
        builder.AddApplicationPart(typeof(DynamicController).Assembly);
        builder.PartManager.FeatureProviders.Add(new BuilderControllerSwitch());
        builder.AddJsonOptions(o => ConfigureJson(o.JsonSerializerOptions));
        builder.Services.TryAddSingleton<IDataSourceProviderResolver>(sp =>
            sp.GetService<DataSourceProviderResolver>()
            ?? new DataSourceProviderResolver(sp.GetServices<DataSourceConfiguration>()
                .GroupBy(c => c.DataSourceType.RecordInterfaceType()!)
                .ToDictionary(g => g.Key, g => g.Last())));
        return builder;
    }

    /// <summary>
    /// Adds the data API (<see cref="AddTernaryDataApi"/>) and also exposes
    /// <see cref="BuilderController"/>, which creates, updates and drops databases, schemas, tables
    /// and migrations. Its actions require the <see cref="BuilderController.PolicyName"/>
    /// authorization policy; unless the application registers that policy itself, it is registered
    /// as "any authenticated user", so register a stricter one for anything beyond development.
    /// </summary>
    /// <param name="builder">The MVC builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IMvcBuilder AddTernaryDataBuilderApi(this IMvcBuilder builder)
    {
        builder.AddTernaryDataApi();
        builder.PartManager.FeatureProviders.OfType<BuilderControllerSwitch>().First().Enabled = true;
        builder.Services.AddAuthorization();
        builder.Services.PostConfigure<AuthorizationOptions>(o =>
        {
            if (o.GetPolicy(BuilderController.PolicyName) == null)
                o.AddPolicy(BuilderController.PolicyName, p => p.RequireAuthenticatedUser());
        });
        return builder;
    }

    /// <summary>
    /// Adds <see cref="ApiExceptionMiddleware"/>, which turns API, not-found, read-only and
    /// invalid-type exceptions into JSON error responses.
    /// </summary>
    /// <param name="app">The application builder.</param>
    /// <returns>The same builder, for chaining.</returns>
    public static IApplicationBuilder UseTernaryDataApi(this IApplicationBuilder app)
        => app.UseMiddleware<ApiExceptionMiddleware>();

    /// <summary>
    /// Adds the <see cref="Key"/> converter and the <see cref="IRecord.TimeStamp"/> modifier to
    /// <paramref name="options"/>.
    /// </summary>
    /// <param name="options">The serializer options to configure.</param>
    public static void ConfigureJson(JsonSerializerOptions options)
    {
        options.Converters.Add(new KeyJsonConverter());
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
            .WithAddedModifier(TimeStampJsonConverter.ApplyToRecords);
    }
}

/// <summary>
/// Removes <see cref="BuilderController"/> from the discovered controllers unless
/// <see cref="TernaryDataApiExtensions.AddTernaryDataBuilderApi"/> enabled it. Runs after MVC's own
/// controller discovery, which is registered first.
/// </summary>
internal sealed class BuilderControllerSwitch : IApplicationFeatureProvider<ControllerFeature>
{
    public bool Enabled { get; set; }

    public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
    {
        if (!Enabled)
            feature.Controllers.Remove(typeof(BuilderController).GetTypeInfo());
    }
}
