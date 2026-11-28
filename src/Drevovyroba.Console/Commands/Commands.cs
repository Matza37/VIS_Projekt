using Drevovyroba.ConsoleApp.UI;
using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Security;
using Drevovyroba.Domain.Services;

namespace Drevovyroba.ConsoleApp.Commands;

/// <summary>Command – akce konzole zapouzdřená do objektu (parametry se zadají před spuštěním).</summary>
public interface ICommand
{
    string Name { get; }
    OperationResult Execute();
}

/// <summary>Invoker – spouští příkazy, vypisuje výsledek a zapisuje historii (čas, uživatel, název, výsledek) do auditu.</summary>
public sealed class CommandExecutor(NotificationService audit, CurrentUser user)
{
    public sealed record HistoryEntry(DateTime Time, string User, string Command, bool Success, string Result);
    private static readonly List<HistoryEntry> _history = [];
    public static IReadOnlyList<HistoryEntry> History => _history;

    public bool Run(ICommand command)
    {
        try
        {
            var result = command.Execute();
            Ui.Result(result);
            Record(command, true, result.Message);
            return true;
        }
        catch (DomainException ex)
        {
            Ui.Error(ex.Message);
            Record(command, false, ex.Message);
            return false;
        }
    }

    private void Record(ICommand command, bool success, string result)
    {
        _history.Add(new HistoryEntry(DateTime.Now, user.Login, command.Name, success, result));
        try { audit.RecordCommand(user, command.Name, success, result); } catch (DomainException) { }
    }
}

// ---------- Výroba ----------

public sealed class StartProductionCommand(ProductionService s, CurrentUser u, int machineId, int taskId) : ICommand
{
    public string Name => $"StartProduction(stroj {machineId}, úkol {taskId})";
    public OperationResult Execute() => s.StartTask(u, machineId, taskId);
}

public sealed class FinishProductionCommand(ProductionService s, CurrentUser u, int machineId, decimal actualKg) : ICommand
{
    public string Name => $"FinishProduction(stroj {machineId}, {actualKg} kg)";
    public OperationResult Execute() => s.FinishTask(u, machineId, actualKg);
}

public sealed class ReportFaultCommand(ProductionService s, CurrentUser u, int machineId, FaultType type, int? minutes, string? description) : ICommand
{
    public string Name => $"ReportFault(stroj {machineId}, {type})";
    public OperationResult Execute() => s.ReportFault(u, machineId, type, minutes, description);
}

public sealed class RepairMachineCommand(ProductionService s, CurrentUser u, int machineId) : ICommand
{
    public string Name => $"RepairMachine(stroj {machineId})";
    public OperationResult Execute() => s.RepairMachine(u, machineId);
}

// ---------- Logistika ----------

public sealed class StartRouteCommand(LogisticsService s, CurrentUser u, int? driverId) : ICommand
{
    public string Name => "StartRoute";
    public OperationResult Execute() => s.StartRoute(u, driverId);
}

public sealed class ConfirmLoadingCommand(LogisticsService s, CurrentUser u, int taskId, IReadOnlyDictionary<int, decimal> loaded) : ICommand
{
    public string Name => $"ConfirmLoading(úkol {taskId})";
    public OperationResult Execute() => s.ConfirmLoading(u, taskId, loaded);
}

public sealed class ConfirmArrivalCommand(LogisticsService s, CurrentUser u, int taskId) : ICommand
{
    public string Name => $"ConfirmArrival(úkol {taskId})";
    public OperationResult Execute() => s.ConfirmArrival(u, taskId);
}

public sealed class ConfirmDeliveryCommand(LogisticsService s, CurrentUser u, int taskId) : ICommand
{
    public string Name => $"ConfirmDelivery(úkol {taskId})";
    public OperationResult Execute() => s.ConfirmDelivery(u, taskId);
}

public sealed class ReportDelayCommand(LogisticsService s, CurrentUser u, int minutes, int? driverId) : ICommand
{
    public string Name => $"ReportDelay({minutes} min)";
    public OperationResult Execute() => s.ReportDelay(u, minutes, driverId);
}

/// <summary>Obecný příkaz pro jednodušší akce vlastníka (potvrzení požadavku, zrušení objednávky …).</summary>
public sealed class DelegateCommand(string name, Func<OperationResult> action) : ICommand
{
    public string Name => name;
    public OperationResult Execute() => action();
}
