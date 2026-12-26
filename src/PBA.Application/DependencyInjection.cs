using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using PBA.Application.Common.Behaviors;
using PBA.Application.Features.ChannelAnalytics;

namespace PBA.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationDependencies(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;

        services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(assembly);
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
        });
        services.AddValidatorsFromAssembly(assembly);
        services.AddSingleton<ShortGuessCheckCache>();

        return services;
    }
}
