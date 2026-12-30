using Microsoft.Extensions.DependencyInjection;

namespace SonkinRecipes.UI;

public static class ServiceRegistration
{
    /// <summary>Everything the shared screens need. Each app says how it reaches its server, and can add an <see cref="SonkinRecipes.Core.IPictureReader"/> to read pictures itself.</summary>
    public static IServiceCollection AddRecipeUI(this IServiceCollection services, Func<IServiceProvider, HttpClient> server)
    {
        services.AddScoped(server);
        services.AddScoped<RecipeApi>();
        services.AddScoped<SessionState>();
        services.AddScoped<RecipeFilter>();
        services.AddScoped<WeekChoice>();
        services.AddScoped<UnitChoice>();
        return services;
    }
}
