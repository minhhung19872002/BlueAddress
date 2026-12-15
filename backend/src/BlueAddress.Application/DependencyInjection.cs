using BlueAddress.Application.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAddress.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var asm = typeof(DependencyInjection).Assembly;
        // Register every concrete *Service class in Application.Features as scoped (self + interfaces).
        foreach (var t in asm.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && t.Namespace?.StartsWith("BlueAddress.Application.Features") == true && t.Name.EndsWith("Service")))
        {
            services.AddScoped(t);
            foreach (var i in t.GetInterfaces()) services.AddScoped(i, sp => sp.GetRequiredService(t));
        }
        return services;
    }
}
