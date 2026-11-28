using Drevovyroba.ConsoleApp.Commands;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Security;
using Drevovyroba.Infrastructure;

namespace Drevovyroba.ConsoleApp.Screens;

/// <summary>Přihlášený uživatel konzole a zvolený stroj.</summary>
public sealed class Session(AppServices app, CurrentUser user)
{
    public AppServices App { get; } = app;
    public CurrentUser User { get; } = user;
    public MachineDto? Machine { get; set; }
    public CommandExecutor Exec { get; } = new(app.Notifications, user);
}
