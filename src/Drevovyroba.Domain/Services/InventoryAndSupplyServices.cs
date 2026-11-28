using Drevovyroba.Domain.Common;
using Drevovyroba.Domain.Dtos;
using Drevovyroba.Domain.Events;
using Drevovyroba.Domain.Model;
using Drevovyroba.Domain.Scheduling;
using Drevovyroba.Domain.Security;

namespace Drevovyroba.Domain.Services;

/// <summary>Fasáda UC-05 Sklad a UC-20 Kontrola minimálních zásob.</summary>
public sealed class InventoryService(ServiceContext context) : ApplicationService(context)
{
    public IReadOnlyList<StockRowDto> GetStockOverview(CurrentUser user) => Run(nameof(GetStockOverview), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var openTasks = uow.ProductionTasks.GetOpen();
        var requests = uow.SupplyRequests.GetByStatus(SupplyRequestStatus.Potvrzeno, SupplyRequestStatus.Nalozeno);
        var rows = new List<StockRowDto>();
        foreach (var p in uow.Products.GetAll().OrderBy(p => p.Name))
            rows.Add(new StockRowDto("Výrobek", p.Id, p.Name, p.StockKg, p.ReservedKg, p.AvailableKg,
                openTasks.Where(t => t.Product == p).Sum(t => t.PlannedKg), p.MinStockKg, p.IsBelowMinimum()));
        foreach (var m in uow.RawMaterials.GetAll().OrderBy(m => m.Name))
            rows.Add(new StockRowDto("Surovina", m.Id, m.Name, m.StockKg, m.ReservedKg, m.AvailableKg,
                requests.SelectMany(r => r.Items).Where(i => i.RawMaterial == m).Sum(i => i.QuantityKg), m.MinStockKg, m.IsBelowMinimum()));
        return rows;
    });

    /// <summary>UC-05: ruční korekce skladu s povinným důvodem (audit STOCK_ADJUSTED).</summary>
    public OperationResult AdjustStock(CurrentUser user, string kind, int id, decimal newStockKg, string reason) => Run(nameof(AdjustStock), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Důvod korekce je povinný.");
        if (newStockKg < 0) throw new DomainException("Stav skladu nesmí být záporný.");
        if (kind == "Surovina")
        {
            var m = uow.RawMaterials.GetById(id) ?? throw new NotFoundException("Surovina nenalezena.");
            var old = m.StockKg;
            m.AdjustStock(newStockKg);
            uow.AddEvent(new StockAdjustedEvent(user.Id, "raw_materials", m, m.Name, old, newStockKg, reason.Trim()));
        }
        else
        {
            var p = uow.Products.GetById(id) ?? throw new NotFoundException("Výrobek nenalezen.");
            var old = p.StockKg;
            p.AdjustStock(newStockKg);
            uow.AddEvent(new StockAdjustedEvent(user.Id, "products", p, p.Name, old, newStockKg, reason.Trim()));
        }
        return Result("Stav skladu byl upraven.", Complete(uow));
    });

    /// <summary>UC-20 (aktor Čas, nebo ručně vlastník): výrobky pod minimem → úkol výroby, suroviny pod minimem → návrh požadavku.</summary>
    public OperationResult RunMinimumStockCheck(CurrentUser user) => Run(nameof(RunMinimumStockCheck), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var findings = new List<string>();
        var openTasks = uow.ProductionTasks.GetOpen();
        foreach (var p in uow.Products.GetActive().Where(p => p.IsBelowMinimum()))
        {
            if (openTasks.Any(t => t.Product == p)) continue;
            var kg = Kg.CeilTo100(p.MinStockKg - p.AvailableKg);
            var task = new ProductionTask(DocumentNumberGenerator.Instance.NextTaskNumber(uow, Clock.Now.Year), p, null, kg, Priority.Normalni);
            uow.ProductionTasks.Add(task);
            findings.Add($"{p.Name} pod minimem → úkol výroby {task.Number} ({Kg.Format(kg)})");
        }

        var openRequests = uow.SupplyRequests.GetByStatus(SupplyRequestStatus.Navrh, SupplyRequestStatus.Potvrzeno, SupplyRequestStatus.Nalozeno);
        var needs = new List<(RawMaterial, decimal)>();
        foreach (var m in uow.RawMaterials.GetAll().Where(m => m.IsBelowMinimum()))
        {
            if (openRequests.Any(r => r.Contains(m))) continue;
            var kg = Kg.CeilTo100(m.MinStockKg - m.AvailableKg);
            needs.Add((m, kg));
            findings.Add($"{m.Name} pod minimem → návrh požadavku {Kg.Format(kg)}");
        }
        SupplyPlanner.Propose(uow, needs);

        uow.AddEvent(new MinimumStockEvent(user.Id, findings));
        var commit = Complete(uow);
        return Result(findings.Count == 0 ? "Všechny zásoby jsou nad minimem (nebo už mají otevřený úkol/požadavek)."
            : $"Kontrola minim dokončena: {findings.Count} nálezů.", commit, findings);
    });
}

/// <summary>Fasáda UC-08 Požadavky na dodavatele surovin.</summary>
public sealed class SupplyService(ServiceContext context) : ApplicationService(context)
{
    public IReadOnlyList<SupplyRequestDto> GetRequests(CurrentUser user, bool onlyOpen) => Run(nameof(GetRequests), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        return uow.SupplyRequests.GetAll().Where(r => !onlyOpen || r.IsOpen).OrderBy(r => r.Status).ThenBy(r => r.Id)
            .Select(r => r.ToDto()).ToList();
    });

    /// <summary>UC-08: potvrzení návrhu – požadavek se zařadí do nejbližšího generování plánu jízd (úkol vyzvednutí).</summary>
    public OperationResult ConfirmRequest(CurrentUser user, int id) => Run(nameof(ConfirmRequest), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var r = uow.SupplyRequests.GetById(id) ?? throw new NotFoundException("Požadavek nenalezen.");
        r.Confirm();
        return Result($"Požadavek #{r.Id} potvrzen ({r.Describe()}). Vyzvednutí se zařadí při generování plánu jízd.", Complete(uow));
    });

    public OperationResult CancelRequest(CurrentUser user, int id) => Run(nameof(CancelRequest), uow =>
    {
        AuthorizationService.Require(user, Role.Owner);
        var r = uow.SupplyRequests.GetById(id) ?? throw new NotFoundException("Požadavek nenalezen.");
        r.Cancel();
        return Result($"Požadavek #{r.Id} zrušen.", Complete(uow));
    });
}
