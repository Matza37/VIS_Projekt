# IS Dřevovýroba

Informační systém pro malou dřevovýrobu (brikety, pelety, polínka): příjem objednávek, plánování výroby, zásobování dřevem a rozvoz. Semestrální projekt VIS.

- **Konzolová aplikace** pro vlastníka, operátory výroby a řidiče (přímo volá BL + DAL).
- **Webový e-shop** pro zákazníky (ASP.NET Core Minimal API + statické HTML/JS, bez MVC/Razor).
- **Dvě úložiště** přepínatelná konfigurací: PostgreSQL (ADO.NET/Npgsql, bez Entity Frameworku) a JSON soubory.

Kód je v angličtině, komentáře, UI a dokumentace česky.

Stručný návod ke spuštění/ukončení a přehled, kde a kdy se zapisují data: [navod.txt](navod.txt). Studijní dokumentace (každý soubor, vzory, odpovědi na otázky z návrhu): [docs/dokumentace.md](docs/dokumentace.md).

---

## 1. Co nainstalovat (Windows)

| Nástroj | Odkud | Poznámka |
|---|---|---|
| .NET 10 SDK | https://dotnet.microsoft.com/download/dotnet/10.0 | ověření: `dotnet --version` (10.x) |
| Git | https://git-scm.com/download/win | |
| Visual Studio Code | https://code.visualstudio.com | rozšíření **C# Dev Kit** (VS Code ho po otevření sám nabídne) |
| Docker Desktop | https://www.docker.com/products/docker-desktop | pro PostgreSQL; bez Dockeru lze běžet nad JSON |
| Windows Terminal | Microsoft Store (ve Windows 11 už je) | konzole korektně zachytí klávesy F5/F8 |

## 2. Stažení projektu

```powershell
cd C:\Projekty            # libovolná složka
git clone https://github.com/Matza37/VIS_Projekt.git
cd VIS_Projekt
code .                    # otevře projekt ve VS Code
```

## 3. Spuštění databáze (PostgreSQL v Dockeru)

Spusťte Docker Desktop a v kořeni projektu:

```powershell
docker compose -f db/docker-compose.yml up -d
```

Vznikne kontejner `drevovyroba-db` (PostgreSQL 16, port 5432, databáze/uživatel/heslo `drevovyroba`). Schéma tabulek i demo data si aplikace vytvoří sama při prvním spuštění (`db/schema.sql`).

Zastavení: `docker compose -f db/docker-compose.yml down` (data zůstanou ve volume; `down -v` je smaže).

## 4. Spuštění aplikací

Webový e-shop (terminál 1):

```powershell
dotnet run --project src/Drevovyroba.Web
```

Pak otevřete http://localhost:5080.

Konzole pro zaměstnance (terminál 2, ideálně ve Windows Terminalu):

```powershell
dotnet run --project src/Drevovyroba.Console
```

Obě aplikace sdílejí stejné úložiště, takže objednávka z e-shopu se hned objeví v konzoli vlastníka.

Ve VS Code lze totéž spustit přes **Run and Debug** (F5): připravené konfigurace *Web (SQL)*, *Web (JSON)*, *Konzole (SQL)*, *Konzole (JSON)* a kombinace *Web + Konzole*.

### Přepínače

| Parametr | Význam |
|---|---|
| `--storage json` / `--storage sql` | volba úložiště (výchozí podle `appsettings.json`: `Sql`) |
| `--reset` | smaže data a nahraje znovu demo data |
| `--external gateway` / `--external stub` | externí služby (mapy, SMS/e-mail): Gateway se simulovaným API, nebo Service Stub |
| `--data cesta`, `--logs cesta`, `--connection "..."` | vlastní složka JSON dat, logů, connection string |

Příklad bez Dockeru: `dotnet run --project src/Drevovyroba.Console -- --storage json`.
Úložiště se volí při spuštění aplikace; aktivní úložiště ukazuje hlavička konzole i stránka `/api/info`.

## 5. Demo účty

Heslo u všech účtů: **`Heslo123!`**

| Aplikace | Login | Role |
|---|---|---|
| Konzole | `vlastnik` | vlastník (objednávky, plánování, zásobování, telefonická objednávka, diagnostika) |
| Konzole | `operator1`, `operator2` | operátor výroby (start/dokončení výroby, poruchy strojů) |
| Konzole | `ridic1`, `ridic2` | řidič (trasa dne, nakládka, doručení, zpoždění) |
| E-shop | `novak@example.cz`, `svoboda@example.cz` | registrovaní zákazníci |

Demo data se generují relativně k dnešnímu dni: běžící výroba briket (PR-001), výroba ve frontě (PR-002), trasa řidiče 2 na dnešek, potvrzený závoz dubu z pily pro řidiče 1, telefonický zákazník Dvořák bez účtu.

### Doporučený průchod na prezentaci

1. E-shop: katalog → košík → přihlášení `novak@example.cz` → rekapitulace (termín dodání, doprava, sleva) → potvrzení objednávky.
2. Konzole `vlastnik`: notifikace o nové objednávce, detail objednávky, plán výroby a zásobování.
3. Konzole `operator1`: dokončení výroby PR-001, nahlášení poruchy stroje (přepočet ohrožených objednávek).
4. Konzole `ridic2`: start trasy, potvrzení nakládky/doručení, nahlášení zpoždění.
5. Diagnostika (vlastník): SQL log posledního commitu (Unit of Work), ukázka Identity Map, přepnutí SQL ⇄ JSON, simulovaný čas, odeslané zprávy, mapa vzorů.

## 6. Testy

```powershell
dotnet test
```

Testy běží nad JSON úložištěm v dočasné složce. Pro spuštění i nad PostgreSQL nastavte proměnnou prostředí:

```powershell
$env:DREVOVYROBA_TEST_PG = "Host=localhost;Port=5432;Database=drevovyroba;Username=drevovyroba;Password=drevovyroba"
dotnet test
```

## 7. Struktura řešení

```
Drevovyroba.slnx
appsettings.json              konfigurace (úložiště, connection string, externí služby)
db/schema.sql                 DDL PostgreSQL
db/docker-compose.yml         databáze v Dockeru
src/Drevovyroba.Domain        BL: doménový model, služby (Service Layer), DTO, rozhraní repozitářů, vzory
src/Drevovyroba.Data.Sql      DAL PostgreSQL: Data Mappery, Unit of Work, Identity Map
src/Drevovyroba.Data.Json     DAL JSON: stejná rozhraní nad soubory v data/json
src/Drevovyroba.Infrastructure konfigurace, logování, externí služby, demo data, composition root
src/Drevovyroba.Console       konzolové UI (Command pattern)
src/Drevovyroba.Web           Minimal API + wwwroot (HTML/CSS/JS)
tests/Drevovyroba.Tests       xUnit testy (doména + celý scénář)
publish.ps1                   sestavení spustitelných .exe do publish/
```

## 8. Použité návrhové vzory

| Vzor | Kde |
|---|---|
| Domain Model | `Domain/Model/*` |
| Service Layer / Facade, Layer Supertype | `Domain/Services/*`, `ServiceBase.cs` (`ApplicationService`) |
| Data Mapper | `Data.Sql/Mappers/*`, `Data.Json/Mappers/*` |
| Unit of Work | `Data.Sql/SqlUnitOfWork.cs`, `Data.Json/JsonUnitOfWork.cs` |
| Identity Map | `Data.Sql/SqlUnitOfWork.cs` (`IdentityMap`), JSON obdobně |
| Lazy Load | `Order.Customer`, `Product.Recipe` (načítání přes `Func`) |
| Abstract Factory | `IDataStoreFactory` → `SqlDataStoreFactory`, `JsonDataStoreFactory` |
| Singleton | `AppConfig`, `DbConnectionFactory`, `DocumentNumberGenerator` |
| Strategy | `IDeliveryEstimateStrategy` (3 varianty), `IShippingPriceStrategy`, `IDiscountPolicy` |
| Special Case | `NoDiscount` |
| Observer | `Domain/Events/*` (`DomainEventPublisher`, audit, notifikace vlastníka a zákazníka) |
| Command | `Console/Commands/Commands.cs` (`ICommand`, `CommandExecutor` s historií) |
| Factory Method | `RouteTaskCreator` → `DeliveryTaskCreator`, `PickupTaskCreator` |
| Template Method, Inheritance Mappers | `RouteTaskMapperBase` → `DeliveryTaskMapper`, `PickupTaskMapper` |
| Single Table Inheritance | tabulka `route_tasks` (`task_type` D/P) |
| Class Table Inheritance | `user_accounts` + `customers` / `employees` |
| Embedded Value / Value Object | `Money`, `Quantity`, `Address`, `LogDimensions` |
| Serialized LOB | `delivery_configuration` (jsonb) |
| Gateway, Mapper, Service Stub | `Infrastructure/External/*` (mapy, SMS/e-mail) |
| DTO | `Domain/Dtos/Dtos.cs` |

Přehled je dostupný i přímo v konzoli: Diagnostika → Mapa vzorů.

## 9. Bezpečnost

Hesla SHA-256 se solí, cookie autentizace (HttpOnly, SameSite=Strict), ochrana proti CSRF (hlavička `X-CSRF-TOKEN`), kontrola rolí v každé fasádě (`AuthorizationService.Require`), zákazník vidí jen své objednávky, všechny SQL dotazy parametrizované.

## 10. Odchylky od návrhu

- Časy v DB jako `timestamp` (bez časové zóny) místo `timestamptz`; aplikace pracuje v místním čase.
- Demo data generuje C# seeder (relativně k dnešku) místo statického `seed.sql`.
- Sklad dubu 700 kg (z toho 400 kg rezervováno), PR-002 = polínka dub 900 kg, OBJ-0001 = 120 balení briket.
- Vlastní CSS místo Bootstrapu.
- Potvrzení závozu (UC-08) vytvoří úkol vyzvednutí až při generování plánu trasy (UC-09).
- Testy používají JSON úložiště v dočasné složce místo in-memory repozitáře.
- Web běží na portu 5080.
- Notifikace bez konkrétního příjemce jdou všem vlastníkům.
- Vlastník má v menu volbu **R** pro náhled menu řidiče.
- F5/F8 v konzoli fungují i jako klávesy D/P (terminál VS Code si F5 může zabrat, proto konfigurace spouští externí terminál).

## 11. Spustitelná verze (.exe)

```powershell
./publish.ps1
```

Vytvoří `publish/web` a `publish/console` (self-contained win-x64) a spouštěče `start-web.cmd` a `start-konzole.cmd`.
