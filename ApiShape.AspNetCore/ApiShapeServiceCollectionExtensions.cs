using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ApiShape;
using ApiShape.AspNetCore;

namespace Microsoft.Extensions.DependencyInjection;

public static class ApiShapeServiceCollectionExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="ApiShaper"/> and the web options used by <see cref="SelectedJsonResult"/> and
    /// <see cref="ApiShapeResultFilter"/>. Field names are camelCase, like ASP.NET Core's JSON, unless
    /// <paramref name="configureSelector"/> sets another <see cref="FieldSelectorOptions.PropertyNamingPolicy"/>.
    /// No <see cref="FieldSelector"/> is registered: one the app registers itself is left alone and not used here.
    /// </summary>
    public static IServiceCollection AddApiShape(this IServiceCollection services,
        Action<FieldSelectorOptions>? configureSelector = null, Action<ApiShapeWebOptions>? configureWeb = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(provider =>
        {
            // Field names follow ASP.NET Core's default JSON casing (camelCase), so ?fields= uses the names clients see.
            var options = ApiShaper.CreateDefaultOptions();
            configureSelector?.Invoke(options);
            var jsonOptions = provider.GetService<IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>>()?.Value.SerializerOptions;
            return new ApiShaper(options, jsonOptions);
        });

        var webOptions = services.AddOptions<ApiShapeWebOptions>();
        if (configureWeb is not null)
            webOptions.Configure(configureWeb);

        return services;
    }

    /// <summary>Applies field selection to every controller action whose request names fields. <see cref="SkipApiShapeAttribute"/> opts an action out.</summary>
    public static MvcOptions AddApiShapeFilter(this MvcOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Filters.Add<ApiShapeResultFilter>();
        return options;
    }
}
