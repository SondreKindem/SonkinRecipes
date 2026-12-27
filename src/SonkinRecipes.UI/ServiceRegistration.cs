using Microsoft.Extensions.DependencyInjection;

namespace SonkinRecipes.UI;

public static class ServiceRegistration
{
    /// <summary>Everything the shared screens need. Each app only says where its server is.</summary>
    public static IServiceCollection AddRecipeUI(this IServiceCollection services, Uri server)
    {
        services.AddScoped(_ => new HttpClient { BaseAddress = server });
        services.AddScoped<RecipeApi>();
        services.AddScoped<SessionState>();
        return services;
    }
}
