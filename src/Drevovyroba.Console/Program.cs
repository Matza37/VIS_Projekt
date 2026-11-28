using System.Text;
using Drevovyroba.ConsoleApp.Screens;
using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Security;
using Drevovyroba.Infrastructure;
using Drevovyroba.Infrastructure.Configuration;

// IS Dřevovýroba – konzolová aplikace pro vlastníka, operátory a řidiče.
// Parametry: --storage sql|json   --external stub|gateway   --reset (obnoví demo data)

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var config = AppConfig.Load(args);
AppServices app;
try
{
    app = new AppServices(config);
    app.EnsureData();
}
catch (Exception ex)
{
    Ui.Error($"Nepodařilo se připojit k úložišti {config.Storage}: {ex.Message}");
    if (config.Storage == StorageKind.Sql)
        Console.WriteLine("Spusťte PostgreSQL (docker compose -f db/docker-compose.yml up -d), nebo použijte JSON: dotnet run --project src/Drevovyroba.Console -- --storage json");
    return 1;
}

CurrentUser? user = null;
Session? session = null;
Ui.HeaderProvider = () => (
    "IS DŘEVOVÝROBA – KONZOLE",
    user is null ? "Nepřihlášen" : $"Uživatel: {user.Login} ({user.Role.Text()}) | Úložiště: {app.DataStore.Name}",
    $"Ext. služby: {app.External.Mode}",
    $"Čas: {app.Clock.Now.ToString("ddd dd.MM.yyyy HH:mm", Ui.Cz)}{(app.Clock.IsSimulated ? " (sim.)" : "")}" +
        (session?.Machine is { } m ? $" | Stroj {m.Code} {m.Name}" : ""));

try
{
    while (true)
    {
        // UC-27 Přihlášení
        Ui.Screen("PŘIHLÁŠENÍ [UC-27]");
        Console.WriteLine(" Demo účty: vlastnik, operator1, operator2, ridic1, ridic2 (heslo Heslo123!)");
        Console.WriteLine(" Prázdný login = konec aplikace.\n");
        var login = Ui.ReadText("Uživatelské jméno", required: false);
        if (login.Length == 0) break;
        var password = ReadPassword("Heslo: ");
        try
        {
            var u = app.Auth.Login(login, password);
            if (u.Role == Role.Customer) { Ui.Error("Zákazníci objednávají přes webový e-shop."); Ui.Pause(); continue; }
            user = u;
            session = new Session(app, u);
            app.Logger.Info("Login", $"Konzole: přihlášen {u.Login} ({u.Role})");
            switch (u.Role)
            {
                case Role.Owner: new OwnerScreens(session).Run(); break;
                case Role.Operator: new OperatorScreens(session).Run(); break;
                case Role.Driver: new DriverScreens(session).Run(); break;
            }
        }
        catch (DomainException ex)
        {
            Ui.Error(ex.Message);
            Ui.Pause();
        }
        user = null;
        session = null;
    }
}
catch (EndOfStreamException)
{
    // konec vstupu (např. přesměrovaný vstup při testu)
}
return 0;

static string ReadPassword(string prompt)
{
    Console.Write(prompt);
    if (Console.IsInputRedirected) return Console.ReadLine() ?? throw new EndOfStreamException();
    var sb = new StringBuilder();
    while (true)
    {
        var k = Console.ReadKey(true);
        if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); return sb.ToString(); }
        if (k.Key == ConsoleKey.Backspace && sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
        else if (!char.IsControl(k.KeyChar)) { sb.Append(k.KeyChar); Console.Write('*'); }
    }
}
