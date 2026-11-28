namespace Drevovyroba.Domain.Common;

/// <summary>Role uživatele (RBAC).</summary>
public enum Role { Customer, Owner, Operator, Driver }

/// <summary>Typ výrobku = zároveň typ výroby stroje.</summary>
public enum ProductType { Logs, Briquettes, Pellets }

public enum OrderStatus { Prijato, VeVyrobe, CekaNaMaterial, PripravenoKZavozu, NaCeste, Doruceno, Zruseno }

public enum ProductionStatus { VeFronte, Probiha, Pozastaveno, Dokonceno, Zruseno }

public enum Priority { Normalni, Vysoka }

public enum MachineStatus { Volny, VProvozu, Porucha }

public enum FaultType { FatalniPorucha, ZasekMaterialu, Jine }

public enum SupplyRequestStatus { Navrh, Potvrzeno, Nalozeno, Naskladneno, Zruseno }

public enum RouteStatus { Planovano, Probiha, Dokonceno }

public enum RouteTaskStatus { Planovano, NaCeste, Splneno, Presunuto, Zruseno }

public enum PackagingType { Volne, Pytle, Paleta }

public enum Channel { Sms, Email }

public enum Severity { Info, Warning, Critical }

/// <summary>České popisky výčtů pro UI.</summary>
public static class EnumTexts
{
    public static string Text(this Role r) => r switch
    {
        Role.Customer => "Zákazník", Role.Owner => "Vlastník", Role.Operator => "Operátor", Role.Driver => "Řidič", _ => r.ToString()
    };

    public static string Text(this ProductType t) => t switch
    {
        ProductType.Logs => "Polínka", ProductType.Briquettes => "Brikety", ProductType.Pellets => "Pelety", _ => t.ToString()
    };

    public static string Text(this OrderStatus s) => s switch
    {
        OrderStatus.Prijato => "Přijato",
        OrderStatus.VeVyrobe => "Ve výrobě",
        OrderStatus.CekaNaMaterial => "Čeká na materiál",
        OrderStatus.PripravenoKZavozu => "Připraveno k závozu",
        OrderStatus.NaCeste => "Na cestě",
        OrderStatus.Doruceno => "Doručeno",
        OrderStatus.Zruseno => "Zrušeno",
        _ => s.ToString()
    };

    public static string Text(this ProductionStatus s) => s switch
    {
        ProductionStatus.VeFronte => "Ve frontě",
        ProductionStatus.Probiha => "Probíhá",
        ProductionStatus.Pozastaveno => "Pozastaveno",
        ProductionStatus.Dokonceno => "Dokončeno",
        ProductionStatus.Zruseno => "Zrušeno",
        _ => s.ToString()
    };

    public static string Text(this Priority p) => p == Priority.Vysoka ? "Vysoká" : "Normální";

    public static string Text(this MachineStatus s) => s switch
    {
        MachineStatus.Volny => "Volný", MachineStatus.VProvozu => "V provozu", MachineStatus.Porucha => "Porucha", _ => s.ToString()
    };

    public static string Text(this FaultType f) => f switch
    {
        FaultType.FatalniPorucha => "Fatální porucha vyžadující servis",
        FaultType.ZasekMaterialu => "Zásek materiálu (rychlá oprava)",
        FaultType.Jine => "Jiné zdržení",
        _ => f.ToString()
    };

    public static string Text(this SupplyRequestStatus s) => s switch
    {
        SupplyRequestStatus.Navrh => "Návrh",
        SupplyRequestStatus.Potvrzeno => "Potvrzeno",
        SupplyRequestStatus.Nalozeno => "Naloženo",
        SupplyRequestStatus.Naskladneno => "Naskladněno",
        SupplyRequestStatus.Zruseno => "Zrušeno",
        _ => s.ToString()
    };

    public static string Text(this RouteStatus s) => s switch
    {
        RouteStatus.Planovano => "Plánováno", RouteStatus.Probiha => "Probíhá", RouteStatus.Dokonceno => "Dokončeno", _ => s.ToString()
    };

    public static string Text(this RouteTaskStatus s) => s switch
    {
        RouteTaskStatus.Planovano => "Plánováno",
        RouteTaskStatus.NaCeste => "Na cestě",
        RouteTaskStatus.Splneno => "Splněno",
        RouteTaskStatus.Presunuto => "Přesunuto",
        RouteTaskStatus.Zruseno => "Zrušeno",
        _ => s.ToString()
    };

    public static string Text(this PackagingType p) => p switch
    {
        PackagingType.Volne => "Volně ložené", PackagingType.Pytle => "V pytlích", PackagingType.Paleta => "Na paletě", _ => p.ToString()
    };
}
