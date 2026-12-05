# IS Dřevovýroba – studijní dokumentace k obhajobě

Tento dokument popisuje hotovou implementaci: architekturu, každý zdrojový soubor, použité vzory, průběh pěti hlavních případů užití v kódu a odpovědi na všechny otázky z návrhu (kolo 1 i kolo 2). Kód v repozitáři je bez komentářů, takže vysvětlení hledej tady.

Repozitář: https://github.com/Matza37/VIS_Projekt (větev `claude/implementace-is`, PR #1).

---

## 1. Shrnutí za 60 sekund (co říct na začátku obhajoby)

- **Co systém dělá:** malá dřevovýroba vyrábí polínka, brikety a pelety ze smrku, buku a dubu. Zákazník objedná na webu, systém podle skladu spočítá termín a cenu, operátoři vyrábějí, řidiči rozvážejí výrobky a vozí dřevo od dodavatelů.
- **Dvě UI:** webový e-shop pro zákazníky (ASP.NET Core **Minimal API** + statické HTML/JS, žádné MVC ani Razor) a **konzolová aplikace** pro vlastníka, operátory a řidiče.
- **Dvě úložiště:** **PostgreSQL** (ADO.NET/Npgsql, bez Entity Frameworku) a **JSON soubory**. Přepínají se konfigurací (`--storage json`). Obě úložiště implementují stejná rozhraní z BL přes vzor **Data Mapper + Unit of Work + Identity Map**; výběr dělá **Abstract Factory** (`IDataStoreFactory`).
- **Vrstvy:** PL (Web, Console) → BL (`Drevovyroba.Domain`: doménový model + aplikační služby/fasády) → DAL (`Data.Sql`, `Data.Json`). Doména nezávisí na ničem (rozhraní repozitářů jsou v BL, implementace v DAL – Dependency Inversion).
- **5 detailně implementovaných UC:** UC-01 objednávka (web), UC-14 dokončení výroby, UC-15 porucha stroje, UC-17 naložení surovin, UC-19 zpoždění na trase (konzole). Všechny včetně alternativních průběhů.
- **Propojení UI:** web i konzole používají stejnou BL a stejné úložiště, takže objednávka z webu se okamžitě objeví v konzoli vlastníka.
- **Ukázka na jedno kliknutí:** konzole po každé akci vypíše žlutý blok „Změny v úložišti“; menu Vlastník → Diagnostika ukáže SQL příkazy s parametry, Identity Map, Lazy Load, audit, log, odeslané zprávy a mapu vzorů.

---

## 2. Architektura

### 2.1 Projekty a závislosti

Závislosti (šipka = „odkazuje na“):

- `Web` → `Infrastructure`, `Domain`
- `Console` → `Infrastructure`, `Domain`
- `Infrastructure` → `Data.Sql`, `Data.Json`, `Domain`
- `Data.Sql` → `Domain`; `Data.Json` → `Domain`
- `Domain` → nic
- `Tests` → `Infrastructure`, `Domain`

| Projekt | Vrstva | Obsah |
|---|---|---|
| `Drevovyroba.Domain` | BL | Doménový model (entity, hodnotové objekty, stavy), aplikační služby (fasády), DTO, rozhraní repozitářů a Unit of Work, strategie, Observer, bezpečnost. **Bez závislostí.** |
| `Drevovyroba.Data.Sql` | DAL | PostgreSQL: SQL mappery, `SqlUnitOfWork`, Identity Map, připojení, log SQL příkazů. |
| `Drevovyroba.Data.Json` | DAL | JSON soubory: JSON mappery, `JsonUnitOfWork`, Identity Map, souborové úložiště se zámkem. |
| `Drevovyroba.Infrastructure` | „lepidlo“ | Konfigurace, výběr úložiště, externí služby (Gateway/Stub), simulovaný čas, logger, demo data, sestavení všech služeb (composition root). |
| `Drevovyroba.Web` | PL | Minimal API endpointy + `wwwroot` (HTML, CSS, JS). |
| `Drevovyroba.Console` | PL | Konzolové obrazovky, menu podle role, Command pattern. |
| `Drevovyroba.Tests` | testy | xUnit: doménová pravidla + celý demo scénář (JSON i SQL). |

`Domain` má `InternalsVisibleTo` pro `Data.Sql`, `Data.Json` a `Tests`: mappery smí nastavovat vlastnosti s `internal set` (např. `Id`, stav) při načítání z úložiště, ale UI je měnit nemůže.

### 2.2 Jak putuje jeden požadavek (UC-01 z webu)

1. Prohlížeč (`rekapitulace.html` → `app.js`) pošle `POST /api/orders` s hlavičkou `X-CSRF-TOKEN` a cookie.
2. `ApiEndpoints.cs` ověří antiforgery token (`AntiforgeryFilter`), z cookie vytvoří `CurrentUser` a zavolá fasádu `OrderService.PlaceOrder(user, dto)`.
3. `ApplicationService.Run()` otevře novou **Unit of Work** (`IDataStoreFactory.CreateUnitOfWork()` – podle konfigurace SQL nebo JSON).
4. Služba ověří roli (`AuthorizationService.Require`), načte entity přes repozitáře (`uow.Products`…). Mapper řádek převede na objekt a uloží do **Identity Map**.
5. Doménové objekty provedou logiku (`Order.Confirm`, `Product.Reserve`, `new ProductionTask`…). Nic se zatím nezapisuje.
6. Služba přidá doménovou událost (`OrderCreatedEvent`) a zavolá `Complete(uow)`: **Observer** pozorovatelé přidají do téže UoW audit, notifikace a záznamy komunikace → `uow.Commit()` zapíše vše v jedné transakci → po úspěchu se odešlou SMS/e-maily.
7. Služba vrátí **DTO** (`OrderPlacedDto`) včetně seznamu změn; endpoint ho vrátí jako JSON; stránka přesměruje na `potvrzeni.html`.

Konzole funguje stejně, jen místo bodů 1–2 je obrazovka (`OperatorScreens`) a příkaz (`FinishProductionCommand` → `CommandExecutor`), který volá tutéž fasádu.

### 2.3 Kde a kdy se zapisují data

- **Kdy:** jen v `Commit()` na konci operace. Jedna operace = jedna Unit of Work = jedna transakce. Čtení nic nezapisuje.
- **SQL:** `SqlUnitOfWork.Commit()` → INSERT nových entit (v pořadí registrace), UPDATE jen změněných sloupců (porovnání se snímkem pořízeným při načtení), DELETE odebraných; vše v `NpgsqlTransaction`. Data leží v Docker volume `drevovyroba-data` (kontejner `drevovyroba-db`).
- **JSON:** `JsonUnitOfWork.Commit()` → změní záznamy v paměti → `JsonFileStore.Save()` přepíše jen změněné soubory (`data/json/<tabulka>.json`) přes dočasný soubor a přejmenování. Po celou dobu UoW drží zámek `data/json/.lock`.
- **Logy:** technický log `logs/app-RRRRMMDD.log`; audit je tabulka `audit_logs` / `audit_logs.json`.
- Podrobný seznam „operace → tabulky“ je v `navod.txt` a v kapitole 5 níže.

---

## 3. Popis všech souborů

### 3.1 Kořen repozitáře

| Soubor | Co dělá |
|---|---|
| `Drevovyroba.slnx` | Solution (nový XML formát .NET 10) se všemi 7 projekty. Podle něj aplikace také hledá kořen projektu (aby web i konzole sdílely `data/json` a `logs`). |
| `appsettings.json` | Konfigurace: `Storage` (`Sql`/`Json`), connection string na PostgreSQL, `JsonDataPath` (`data/json`), `LogPath` (`logs`), `ExternalServices` (`Stub`/`Gateway`), `TimeActorIntervalMinutes` (60 – jak často web spouští UC-20/21). |
| `db/schema.sql` | DDL databáze: 21 tabulek, PK, FK, `CHECK` omezení a indexy. Je vložený do `Data.Sql.dll` jako embedded resource a aplikace ho spustí sama. |
| `db/docker-compose.yml` | PostgreSQL 16 v Dockeru (kontejner `drevovyroba-db`, port 5432, DB/uživatel/heslo `drevovyroba`, volume `drevovyroba-data`). |
| `data/json/.gitkeep` | Drží v gitu prázdnou složku pro JSON úložiště; samotná `*.json` data se do gitu nedávají. |
| `.gitignore` | Vynechá `bin/`, `obj/`, data JSON, zámek, logy, `publish/`. |
| `.vscode/tasks.json` | Úlohy VS Code: build, test, spuštění Dockeru. |
| `.vscode/launch.json` | Spouštěcí konfigurace F5: Web (SQL/JSON), Konzole (SQL/JSON) v externím terminálu, kombinace Web + Konzole. |
| `.vscode/extensions.json` | Doporučí rozšíření C# Dev Kit. |
| `publish.ps1` | Sestaví self-contained `.exe` pro Windows do `publish/web` a `publish/console` (na cílovém PC nemusí být .NET) a vytvoří `start-web.cmd`, `start-konzole.cmd`. |
| `README.md` | Instalace, spuštění, demo účty, testy, struktura, vzory, odchylky. |
| `navod.txt` | Stručný návod ke spuštění/ukončení a přehled, kde a kdy se zapisují data. |

### 3.2 `src/Drevovyroba.Domain` (business vrstva)

**Common/**

| Soubor | Co obsahuje |
|---|---|
| `BaseEntity.cs` | **Layer Supertype** `BaseEntity`: `Id` (Identity Field), `CreatedAt`, `UpdatedAt`, `MarkUpdated()`. `DomainTime` = statický zdroj „teď“, který Infrastructure napojí na simulovaný čas (aby šlo předvádět časově závislé situace). |
| `DomainException.cs` | `DomainException` (porušené business pravidlo → bezpečná hláška uživateli), `AuthorizationException` (nemá oprávnění → HTTP 403), `NotFoundException` (→ 404). |
| `Enums.cs` | Výčty: `Role`, `ProductType`, `OrderStatus`, `ProductionStatus`, `Priority`, `MachineStatus`, `FaultType`, `SupplyRequestStatus`, `RouteStatus`, `RouteTaskStatus`, `PackagingType`, `Channel`, `Severity` + `EnumTexts.Text()` = český text pro UI. |
| `ValueObjects.cs` | **Value Objects** (C# `record`, neměnné, porovnání podle hodnoty): `Money` (CZK, nezáporné, `Add/Subtract/Multiply/Percent`), `Quantity`, `Address` (ulice, město, PSČ = 5 číslic), `LogDimensions` (délka polen 25/33/50 cm, max. šířka štěpiny – **Embedded Value**), `DeliveryConfiguration` (balení, max. vlhkost, poznámka k vykládce – **Serialized LOB**), `DistanceQuote` (km, minuty), `DeliveryEstimate` (datum, důvod, ohroženo), `Kg` (formátování, zaokrouhlení nahoru na 100 kg). |

**External/**

| Soubor | Co obsahuje |
|---|---|
| `Interfaces.cs` | Rozhraní, která BL potřebuje od okolí: `IClock` (čas), `IDistanceService` (vzdálenost adresy), `INotificationSender` (SMS/e-mail), `IAppLogger` (technický log). Implementace jsou v Infrastructure → BL nezávisí na technologii. |

**Model/** (Domain Model – entity s chováním a hlídáním stavů)

| Soubor | Třídy a odpovědnost |
|---|---|
| `Users.cs` | `UserAccount` (abstraktní předek: login, hash, sůl, role – **Class Table Inheritance**), `Customer` (jméno, e-mail, telefon, adresa; `Register()`, `UpdateProfile()`, `IsRegistered`; neregistrovaný = bez loginu), `Employee` (`AssignAccount()`, role nesmí být Customer). |
| `Catalog.cs` | `Supplier` (vzdálenost, dodací lhůta), `RawMaterial` (sklad, rezervace, minimum, výchozí dodavatel; `Reserve`, `ConsumeReserved`, `Receive`, `AdjustStock`), `RecipeItem` (asociační třída produkt–surovina s podílem %), `Product` (cena `Money`, prodejní jednotka, kg/jednotka, sklad/rezervace/minimum; `Reserve`, `AddStock`, `ShipReserved`, `RequiredRawMaterials(kg)`; receptura načítaná **Lazy Load** přes `Func`). |
| `Orders.cs` | `OrderItem` (množství, cena v době objednávky, rozměry polen, konfigurace dodání) a `Order` (číslo, stav, adresa, telefon, ceny, termín, příznak ohrožení; `AddItem` hlídá max 20 000 kg, konstruktor max 100 km; přechody stavů `Confirm`, `MarkInProduction`, `TryMarkReadyForDelivery`, `MarkOnTheWay`, `MarkDelivered`, `ReturnFromRoute`, `Cancel` hlídá `EnsureTransition`; zákazník **Lazy Load**). |
| `Production.cs` | `Machine` (`Occupy`, `Release`, `ReportBreakdown`, `Repair`), `FinishResult` (skutečně vyrobeno, ztráta), `ProductionTask` (`Start`, `Finish` – max plán, `Pause`, `Resume`, `Delay`, `SetPriority`, `CreateRemainder` – nový úkol s vysokou prioritou), `FaultLog` (zásek 1–480 min, u fatální poruchy povinný popis). |
| `Supply.cs` | `SupplyRequest` (požadavek na dodavatele: `Navrh → Potvrzeno → Nalozeno → Naskladneno`, `Zruseno`), `SupplyRequestItem` (surovina + kg). |
| `Logistics.cs` | `RouteTask` (abstraktní úkol jízdy: pořadí, plánovaný čas, stav, km), `DeliveryTask` (rozvoz objednávky), `PickupTask` + `PickupTaskLine` (vyzvednutí surovin, objednané/naložené kg; `ConfirmLoaded` nedovolí víc než objednáno), `DailyRoute` (denní plán řidiče, kapacita vozu 10 000 kg; `Start`, `ApplyDelay` 1–600 min s kontrolou pracovní doby, `Remove`, `Recalculate`, `TryComplete`), `DelayResult` (posunuté a „přetečené“ zastávky). Hierarchie = **Single Table Inheritance** v DB. |
| `Messaging.cs` | `Notification` (upozornění pro vlastníka), `CommunicationLog` (zpráva zákazníkovi, kanál SMS/e-mail), `AuditLog` (kdo, kdy, akce, entita, stará/nová hodnota). |

**Scheduling/**

| Soubor | Co obsahuje |
|---|---|
| `Calendar.cs` | `WorkCalendar` (pracovní dny Po–Pá, `AddWorkingDays`), `WorkingHours` (rozvoz 7:00–16:00, výroba 6:00–14:00, 8 h/den, 50 km/h, zastávka 30 min). |
| `DeliveryEstimation.cs` | Kontrola skladu `Inventory.CheckProducts` → `StockScenario` (`InStock`, `ProductionNeeded`, `MaterialNeeded`), `QueuedDemand` (suroviny potřebné pro úkoly ve frontě), `ProposedOrderKg` (chybějící + minimum, zaokrouhleno na 100 kg). `EstimateContext` (výkon strojů, fronta, porouchané typy, dodací lhůta). **Strategy**: `IDeliveryEstimateStrategy` a 3 implementace `InStockEstimate`, `ProductionNeededEstimate`, `MaterialNeededEstimate`; `DeliveryEstimator` vybere strategii podle scénáře. |

**Pricing/**

| Soubor | Co obsahuje |
|---|---|
| `Pricing.cs` | **Strategy** `IShippingPriceStrategy` → `DistanceShippingStrategy` (zdarma do 10 km, pak 25 Kč/km); `IDiscountPolicy` → `QuantityDiscount` (5 % nad 2 000 kg) a **Special Case** `NoDiscount` (singleton bez slevy, žádné `null`); `PriceCalculator` vrací `PriceBreakdown` (zboží, doprava, sleva, celkem). |

**Persistence/**

| Soubor | Co obsahuje |
|---|---|
| `Repositories.cs` | Rozhraní DAL v BL: `IRepository<T>` a konkrétní `ICustomerRepository`, `IOrderRepository` (`GetByNumber`, `GetByCustomer`, `GetByStatus`…), `IProductRepository` (`GetForUpdate` – zámek řádků), …; `IUnitOfWork` (všechny repozitáře, `RegisterNew/Removed`, `AddEvent`, `AfterCommit`, `Commit`); `CommitResult` (seznam změn); **Abstract Factory** `IDataStoreFactory` (`CreateUnitOfWork`, `InitializeSchema`, `HasData`, `GetCommandLog`). |

**Events/** (Observer)

| Soubor | Co obsahuje |
|---|---|
| `DomainEvents.cs` | Subjekt `DomainEventPublisher` (`Subscribe`, `Publish`), rozhraní `IDomainEventObserver`, základ `DomainEvent` a ~18 událostí (`OrderCreatedEvent`, `ProductionFinishedEvent`, `MachineBreakdownEvent`, `LoadingConfirmedEvent`, `RouteDelayedEvent`, `LoginFailedEvent`…). Každá událost sama říká, jaké auditní záznamy (`AuditEntry`), upozornění vlastníkovi (`OwnerAlert`) a zprávy zákazníkům (`CustomerMessage`) z ní plynou. |
| `Observers.cs` | Tři pozorovatelé: `AuditObserver` (zapíše `AuditLog`), `OwnerNotificationObserver` (zapíše `Notification`), `CustomerNotificationObserver` (zapíše `CommunicationLog` a odeslání SMS/e-mailu naplánuje **až po commitu**). |

**Security/**

| Soubor | Co obsahuje |
|---|---|
| `Security.cs` | `PasswordHasher` (sůl 16 B z `RandomNumberGenerator`, SHA-256(sůl + heslo), porovnání v konstantním čase, min. 8 znaků), `CurrentUser` (přihlášený uživatel; `System` = aktor Čas), `AuthorizationService.Require(user, role…)` (RBAC; vlastník smí vše). |

**Dtos/**

| Soubor | Co obsahuje |
|---|---|
| `Dtos.cs` | Všechny **DTO** mezi UI a BL (C# `record`): `ProductDto`, `QuoteRequestDto`, `OrderQuoteDto`, `PlaceOrderDto`, `OrderPlacedDto`, `OrderDetailDto`, `ProfileDto`, `StockRowDto`, `ProductionTaskDto`, `RouteDto`, `RouteTaskDto`, `NotificationDto`, `AuditDto`… a `OperationResult` (zpráva + „Změny v úložišti“ + varování). Doménové objekty BL neopouštějí. |

**Services/** (Service Layer / Facade)

| Soubor | Co obsahuje |
|---|---|
| `ServiceBase.cs` | `ServiceContext` (společné závislosti), **Layer Supertype** `ApplicationService` s `Run()` (otevře UoW, technické chyby zaloguje a změní na bezpečnou hlášku) a `Complete()` (události → pozorovatelé → `Commit` → akce po commitu); **Singleton** `DocumentNumberGenerator` (`OBJ-RRRR-NNNN`, `PR-RRRR-NNN`, čítač v úložišti); `QuoteCache` (kalkulace UC-01 platná 30 min). |
| `AuthAndCustomerServices.cs` | `AuthService` (UC-27 přihlášení, neúspěch → audit `LOGIN_FAILED`; UC-26 registrace, doplní účet neregistrovanému zákazníkovi se stejným e-mailem), `CustomerService` (UC-03 profil, seznam zákazníků, `FindOrCreateUnregistered` pro telefonickou objednávku), `CatalogService` (UC-28 katalog s filtry), `NotificationService` (UC-24 notifikace, audit, záznam konzolových příkazů). |
| `OrderService.cs` | **UC-01** `CreateQuote` (kalkulace: vzdálenost, kontrola skladu, strategie termínu, cena) a `PlaceOrder` (znovu ověří sklad se zámkem řádků, uloží objednávku, rezervuje, vytvoří úkoly výroby a návrh požadavku na suroviny); UC-02 `GetMyOrders`, `GetOrderDetail` (zákazník jen své); UC-06 `ListOrders`, `CancelOrder` (uvolní rezervace, zruší úkoly ve frontě). |
| `InventoryAndSupplyServices.cs` | `InventoryService`: UC-05 přehled skladu a ruční korekce s důvodem, **UC-20** kontrola minim (úkoly výroby, návrhy požadavků). `SupplyService`: UC-08 seznam, potvrzení a zrušení požadavků. |
| `ProductionService.cs` | UC-12 fronta (nejdřív probíhající, pak vyšší priorita, pak starší úkol), UC-13 `StartTask` (rezervuje suroviny), **UC-14** `FinishTask`, **UC-15** `ReportFault`, UC-23 `RepairMachine`, UC-11 `SetPriority`. |
| `LogisticsService.cs` | UC-09 `GeneratePlan`, UC-16 plán řidiče, `StartRoute`, **UC-17** `ConfirmLoading`, UC-22 `ConfirmArrival`, UC-18 `ConfirmDelivery`, **UC-19** `ReportDelay`, **UC-21** `RecalculateDelayedOrders`. |
| `DomainServices.cs` | Doménové služby přes více agregátů: `EstimateContextBuilder` (sestaví podklady pro strategii termínu), `SupplyPlanner` (sloučí potřeby do návrhů požadavků podle dodavatele), **Factory Method** `RouteTaskCreator` → `DeliveryTaskCreator`, `PickupTaskCreator`, `RouteScheduler` (časy zastávek: start 7:00, jízda podle km, 30 min na zastávku). |
| `DtoMapper.cs` | Převod doménových objektů na DTO (`ToDto()` rozšiřující metody). |

### 3.3 `src/Drevovyroba.Data.Sql` (DAL – PostgreSQL)

| Soubor | Co dělá |
|---|---|
| `SqlInfrastructure.cs` | **Singleton** `DbConnectionFactory` (connection string, otevírá `NpgsqlConnection`); `SqlCommandLog` (posledních 100 SQL příkazů v paměti s parametry – pro Diagnostiku); `Row` (čtení sloupců z `NpgsqlDataReader`); `JsonbValue` (sloupec `jsonb`); `TableRow` (řádek k zápisu – tabulka, id, hodnoty, cizí klíče jako `Func` dopočítané až při insertu); `SqlValue` (tvorba `NpgsqlParameter`). |
| `SqlUnitOfWork.cs` | **Unit of Work**: otevře spojení + transakci `ReadCommitted`, drží **Identity Map** (`(typ, id) → objekt`), seznam nových, načtených (se snímkem řádků) a odebraných entit, události a akce po commitu. `Commit()` = INSERT nových, UPDATE jen změněných sloupců, DELETE, `COMMIT`; vrací seznam změn pro „Změny v úložišti“. Každý příkaz jde do `SqlCommandLog`. |
| `SqlDataStoreFactory.cs` | Konkrétní **Abstract Factory** pro SQL: `CreateUnitOfWork()`, `InitializeSchema()` (při resetu `DROP SCHEMA public CASCADE` a spuštění vloženého `schema.sql`), `HasData()`, `GetCommandLog()`. |
| `Mappers/SqlMapperBase.cs` | Společný předek SQL mapperů: `GetById` (nejdřív Identity Map), `Find`, `Map(Row)`, `ToRows(entity)`, `LoadDependents`, pomocné `P()` (parametr), `Fk()`. Mapper zároveň implementuje rozhraní repozitáře z BL. |
| `Mappers/SqlUserMappers.cs` | **Class Table Inheritance**: `SqlUserMapperBase` + `SqlCustomerMapper` (`user_accounts` JOIN `customers`) a `SqlEmployeeMapper` (`user_accounts` JOIN `employees`); adresa jako **Embedded Value**. |
| `Mappers/SqlCatalogMappers.cs` | `SqlSupplierMapper`, `SqlRawMaterialMapper` (FK na dodavatele), `SqlProductMapper` (**Association Table Mapping** `product_materials` + **Lazy Load** receptury; `GetForUpdate` = `SELECT … FOR UPDATE`). |
| `Mappers/SqlOrderMappers.cs` | `SqlOrderMapper`: `orders` + `order_items` (**Dependent Mapping**), adresa doručení a `LogDimensions` (**Embedded Value**), `delivery_configuration` jako `jsonb` (**Serialized LOB**), zákazník přes **Lazy Load** (**Foreign Key Mapping**). |
| `Mappers/SqlProductionMappers.cs` | `SqlMachineMapper`, `SqlProductionTaskMapper` (FK na produkt, objednávku, stroj, operátora), `SqlFaultLogMapper`. |
| `Mappers/SqlSupplyAndRouteMappers.cs` | `SqlSupplyRequestMapper` (+ položky); **Inheritance Mappers + Template Method**: `RouteTaskMapperBase` mapuje společné sloupce předka, potomci `DeliveryTaskMapper` (`task_type = 'D'`) a `PickupTaskMapper` (`'P'` + `pickup_task_lines`) doplní své; `SqlRouteMapper` (`daily_routes` + úkoly – **Single Table Inheritance**). |
| `Mappers/SqlMessagingMappers.cs` | `SqlNotificationMapper`, `SqlCommunicationLogMapper`, `SqlAuditLogMapper`, `SqlSequenceGateway` (čítač dokladů v tabulce `sequences`, `INSERT … ON CONFLICT DO UPDATE` = atomické zvýšení). |
| `Drevovyroba.Data.Sql.csproj` | Reference na Npgsql 11 a Domain, `schema.sql` jako embedded resource. |

### 3.4 `src/Drevovyroba.Data.Json` (DAL – JSON soubory)

| Soubor | Co dělá |
|---|---|
| `Records.cs` | Záznamy (`record`) přesně podle tabulek SQL: `OrderRecord`, `OrderItemRecord`, `RouteTaskRecord` (s diskriminátorem `TaskType`), … Jsou to „řádky“ JSON souborů. |
| `JsonFileStore.cs` | Načítá tabulky líně (při prvním přístupu), přiděluje ID a čísla dokladů (`_sequences.json`), `Save()` zapíše jen změněné tabulky přes `*.tmp` + přejmenování (atomicky). |
| `JsonUnitOfWork.cs` | **Unit of Work** pro JSON: na začátku získá souborový zámek `.lock` (`FileShare.None`, až 50 pokusů po 100 ms – web a konzole nezapisují současně), vlastní **Identity Map**, sledování změn porovnáním serializovaného JSON snímku, `Commit()` (přidělí ID, zapíše záznamy, uloží soubory, vrátí seznam změn). |
| `JsonDataStoreFactory.cs` | Konkrétní **Abstract Factory** pro JSON (`CreateUnitOfWork`, `InitializeSchema` = smazání souborů, `HasData`). |
| `Mappers/JsonMapperBase.cs` | Společný předek JSON mapperů (obdoba `SqlMapperBase`: Identity Map, `Find`, `ToRecords`). |
| `Mappers/JsonMappers.cs` | JSON mappery všech agregátů (zákazník/zaměstnanec s CTI přes dva soubory, produkt s recepturou a Lazy Load, objednávka s položkami, výroba, požadavky, notifikace, audit, `JsonSequenceGateway`). |
| `Mappers/JsonRouteMappers.cs` | Dědičnost úkolů jízdy v JSON: `JsonRouteTaskMapperBase` + `JsonDeliveryTaskMapper` / `JsonPickupTaskMapper` (Template Method), `JsonRouteMapper`. |

### 3.5 `src/Drevovyroba.Infrastructure`

| Soubor | Co dělá |
|---|---|
| `Configuration/AppConfig.cs` | **Singleton** konfigurace: načte `appsettings.json`, přepíše parametry příkazové řádky (`--storage`, `--external`, `--reset`, `--data`, `--logs`, `--connection`), najde kořen projektu. `StorageKind` = `Sql`/`Json`. |
| `Infrastructure.cs` | `SimulatedClock` (implementace `IClock`; čas lze v Diagnostice posunout a vrátit na skutečný), `AppLogger` (technický log do `logs/app-RRRRMMDD.log`, zámek pro současný zápis z více vláken). |
| `External/DistanceServices.cs` | Vzdálenost: **Service Stub** `DistanceServiceStub` (tabulka měst: Ostrava 12 km, Frýdek-Místek 25, Havířov 20, Karviná 30, Opava 45, Nový Jičín 40, jinak 30 km); **Gateway** `DistanceGateway` → simulované externí API `FakeMapApi` (vrací JSON `distance_m`, `duration_s` podle PSČ) → **Mapper** `DistanceMapper` převede na `DistanceQuote`. |
| `External/NotificationSenders.cs` | SMS/e-mail: **Service Stub** `NotificationSenderStub` (zapíše do logu a do seznamu odeslaných zpráv), **Gateway** `SmsEmailGateway` → `FakeSmsApi` + **Mapper** `MessageMapper`; `ExternalServices` je přepínač STUB/GATEWAY za běhu (implementuje `IDistanceService` i `INotificationSender` a deleguje na zvolenou variantu). |
| `Seeding/DemoDataSeeder.cs` | Demo data relativně k dnešnímu dni (viz kap. 7.25). Zapisuje přes stejnou Unit of Work jako aplikace → stejná data v SQL i JSON. |
| `AppServices.cs` | **Composition root**: nastaví českou kulturu, vytvoří logger, čas, externí služby, úložiště (`RepositoryFactory` = volba Abstract Factory podle konfigurace), zaregistruje pozorovatele a vytvoří všechny fasády. `EnsureData()` při prázdném úložišti nebo `--reset` nahraje demo data. |
| `DiagnosticsService.cs` | Služba pro menu Diagnostika: info o běhu, nastavení času, přepnutí STUB/GATEWAY, SQL log, ukázka Identity Map a Lazy Load, technický log, odeslané zprávy, reset dat, `PatternMap()` (vzor → třída). |

### 3.6 `src/Drevovyroba.Console` (prezentační vrstva – konzole)

| Soubor | Co dělá |
|---|---|
| `Program.cs` | Vstupní bod: načte konfiguraci, vytvoří `AppServices`, zajistí data, nastaví UTF-8; smyčka přihlášení (UC-27, prázdný login = konec) a podle role otevře obrazovky vlastníka, operátora nebo řidiče. |
| `UI/Ui.cs` | Pomocné vykreslování: hlavička (uživatel, role, úložiště, ext. služby, simulovaný čas, stroj), tabulky, barvy (zelená úspěch, žlutá změny, červená chyba), `ReadChoice` (čísla, písmena, F5/F8/ESC), čtení čísel s validací, `Try()` = doménová výjimka se zobrazí jako hláška. |
| `Commands/Commands.cs` | **Command**: `ICommand`, `CommandExecutor` (spustí příkaz, vypíše výsledek a změny, uloží historii a zapíše do auditu `CONSOLE_COMMAND`), konkrétní příkazy `StartProductionCommand`, `FinishProductionCommand`, `ReportFaultCommand`, `RepairMachineCommand`, `StartRouteCommand`, `ConfirmLoadingCommand`, `ConfirmArrivalCommand`, `ConfirmDeliveryCommand`, `ReportDelayCommand` a obecný `DelegateCommand`. |
| `Screens/Session.cs` | Přihlášená relace: uživatel, `AppServices`, `CommandExecutor`, zvolený stroj. |
| `Screens/OperatorScreens.cs` | Výběr stroje, fronta (UC-12), zahájení (UC-13), probíhající výroba s F5 Dokončit (UC-14) a F8 Porucha/zdržení (UC-15), obnovení stroje (UC-23). |
| `Screens/DriverScreens.cs` | Dnešní plán (UC-16), zahájení trasy, detail úkolu: naložení (UC-17), doručení (UC-18), příjezd na sklad (UC-22); nahlášení zpoždění (UC-19). |
| `Screens/OwnerScreens.cs` | Menu vlastníka: notifikace (UC-24), sklad (UC-05), objednávky + telefonická objednávka (UC-06 → UC-01), požadavky (UC-08), plán jízd (UC-09), výroba/priorita/stroje (UC-11, UC-23), aktor Čas (UC-20, UC-21), diagnostika, menu operátora (9) a řidiče (R). |
| `Screens/DiagnosticsScreens.cs` | Diagnostika: 1 čas, 2 STUB/GATEWAY, 3 SQL příkazy, 4 Identity Map + Lazy Load, 5 audit, 6 technický log, 7 odeslané zprávy, 8 historie příkazů, 9 mapa vzorů, X obnovit demo data. |

### 3.7 `src/Drevovyroba.Web` (prezentační vrstva – e-shop)

| Soubor | Co dělá |
|---|---|
| `Program.cs` | Sestaví ASP.NET Core aplikaci: `AppServices` jako singleton, cookie autentizace (`HttpOnly`, `SameSite=Strict`, 8 h; místo přesměrování vrací 401/403), antiforgery s hlavičkou `X-CSRF-TOKEN`, statické soubory z `wwwroot`, `TimeActorService`, mapování API. |
| `Endpoints/ApiEndpoints.cs` | Minimal API: `GET /api/antiforgery`, `GET /api/products`, `/api/products/{id}`, `POST /api/auth/register|login|logout`, `GET /api/auth/me`, `POST /api/orders/quote`, `POST /api/orders`, `GET /api/orders/my`, `/api/orders/{id}`, `GET/PUT /api/profile`, `GET /api/info`. Endpoint jen zavolá fasádu a vrátí DTO. Do e-shopu se smí přihlásit jen zákazník. |
| `WebSupport.cs` | `ErrorHandlingMiddleware` (DomainException → 400, Authorization → 403, NotFound → 404, ostatní → 500 + zápis do logu, uživatel vidí bezpečnou hlášku), `UserClaims` (CurrentUser ↔ cookie claims), `AntiforgeryFilter` (kontrola tokenu u POST/PUT), `TimeActorService` (**aktor Čas**: `BackgroundService` každých 60 min spustí UC-20 a UC-21). |
| `Properties/launchSettings.json` | Porty `http://localhost:5080` a `https://localhost:5081`. |
| `wwwroot/js/app.js` | Společný JS: `Api` (fetch s CSRF tokenem, po přihlášení token obnoví), `Cart` (košík v `localStorage`), hlavička s počtem položek a přihlášeným uživatelem, `requireLogin()`. |
| `wwwroot/css/style.css` | Vlastní styl podle A4 (hnědá, karty). |
| `wwwroot/index.html` | UC-28 katalog: filtry (hledání, typ, materiál, cena), karty produktů, vložení do košíku. |
| `wwwroot/kosik.html` | Košík: změna množství, odebrání, adresa doručení a telefon (předvyplněno z profilu), délka polen, balení; odeslání kalkulace (UC-01 krok 1). |
| `wwwroot/rekapitulace.html` | UC-01 krok 4 / alt. 3.4 / 3a.3: termín, důvod, ceny, sleva; tlačítka Potvrdit závazně / Zrušit. |
| `wwwroot/potvrzeni.html` | UC-01 krok 6: číslo objednávky, stav, termín. |
| `wwwroot/prihlaseni.html`, `registrace.html` | UC-27 a UC-26. |
| `wwwroot/objednavky.html`, `objednavka.html` | UC-02: seznam vlastních objednávek a detail (položky, stav, „Termín se upřesňuje“, zprávy ze `communication_logs`). |
| `wwwroot/profil.html` | UC-03: úprava jména, telefonu, adresy. |

### 3.8 `tests/Drevovyroba.Tests`

| Soubor | Co testuje |
|---|---|
| `DomainTests.cs` | Doprava (zdarma do 10 km, pak 25 Kč/km), sleva vs. Special Case `NoDiscount`, pracovní dny bez víkendu, tři strategie termínu dávají různá data, nepovolený přechod stavu objednávky vyhodí výjimku, PSČ musí mít 5 číslic. |
| `ScenarioTests.cs` | Celý demo scénář přes fasády (UC-01 všechny 3 větve, UC-13/14 vč. ztráty, UC-15 obě větve, UC-23, UC-08/09, UC-17 s nedostatkem, UC-22, UC-19 s přesunem, UC-18, UC-20, UC-21, autorizace cizí objednávky) nad JSON; nad PostgreSQL, když je nastavená proměnná `DREVOVYROBA_TEST_PG`. Druhý test: registrace doplní účet neregistrovanému zákazníkovi. Výsledek: 13/13 na obou úložištích. |

---

## 4. Návrhové vzory – kde jsou a jak je vysvětlit

Na obhajobě: Vlastník → 8 Diagnostika → 9 Mapa vzorů vypíše totéž přímo v aplikaci.

### 4.1 Vzory podnikových aplikací (EAA, Fowler)

| Vzor | Kde v kódu | Jak to vysvětlit jednou větou |
|---|---|---|
| Vícevrstvá architektura | projekty Web/Console → Domain → Data.Sql/Data.Json | Dvě UI a dvě úložiště sdílejí jednu business vrstvu; BL nezná ani UI, ani databázi. |
| Domain Model | `Domain/Model/*.cs` | Pravidla a stavy žijí v entitách (např. `Order.Cancel()` sám ověří, že je to z daného stavu dovolené), ne v SQL ani v UI. |
| Service Layer | `Domain/Services/*Service.cs` | Jednotný vstup do BL pro obě UI: autorizace, transakce (Unit of Work), volání domény, vrácení DTO. |
| Layer Supertype | `BaseEntity`, `ApplicationService`, `SqlMapperBase`, `JsonMapperBase` | Společné věci (Id, časy, otevření UoW, Identity Map) jsou jednou v předkovi. |
| Data Mapper | `Data.Sql/Mappers/*`, `Data.Json/Mappers/*` | Mapper převádí řádek ↔ objekt; doménové objekty nevědí nic o SQL ani JSON (na rozdíl od Active Record). |
| Repository | rozhraní `I*Repository` v BL, implementují je mappery | BL pracuje s „kolekcí objektů“ (`uow.Orders.GetByStatus(...)`), neví, odkud jsou. |
| Unit of Work | `SqlUnitOfWork`, `JsonUnitOfWork` | Sleduje nové, změněné a smazané objekty a zapíše je najednou v jedné transakci při `Commit()`; UPDATE jen změněných sloupců. |
| Identity Map | třída `IdentityMap` v obou UoW | V rámci jedné UoW je každý záznam v paměti jen jednou → dvakrát `GetById(1)` vrátí stejnou instanci (ukázka: Diagnostika 4). |
| Lazy Load | `Order.Customer`, `Product.Recipe` (mapper předá `Func`) | Zákazník objednávky a receptura se načtou až při prvním přístupu (virtual proxy přes delegát). |
| Identity Field | `BaseEntity.Id` ↔ sloupec `id` | Objekt si pamatuje primární klíč svého řádku. |
| Foreign Key Mapping | `orders.customer_id`, `production_tasks.order_id`… | Vazba objektů se uloží jako cizí klíč. |
| Association Table Mapping | `product_materials` (`RecipeItem`) | Vazba M:N produkt–surovina přes spojovací tabulku, navíc s atributem podíl %. |
| Dependent Mapping | `order_items`, `supply_request_items`, `pickup_task_lines` | Položky nemají vlastní repozitář, ukládá je mapper vlastníka (objednávky). |
| Embedded Value | `Address` v `customers`/`orders`/`suppliers`, `LogDimensions` v `order_items` | Hodnotový objekt nemá tabulku, jeho atributy jsou sloupce tabulky vlastníka. |
| Serialized LOB | `order_items.delivery_configuration` (jsonb) | Volitelná konfigurace se uloží jako jeden JSON sloupec. |
| Single Table Inheritance | `route_tasks.task_type` 'D'/'P' | `DeliveryTask` i `PickupTask` jsou v jedné tabulce, typ určuje diskriminátor. |
| Class Table Inheritance | `user_accounts` + `customers` / `employees` | Předek i potomci mají každý svou tabulku se sdíleným `id`. |
| Inheritance Mappers | `RouteTaskMapperBase` + `DeliveryTaskMapper`, `PickupTaskMapper` | Hierarchie mapperů kopíruje hierarchii tříd. |
| Value Object | `Money`, `Quantity`, `Address`, `LogDimensions`, `DistanceQuote` | Neměnné, porovnávají se hodnotou, samy se validují (např. PSČ). |
| Special Case | `NoDiscount` | Místo `null` „žádná sleva“ je objekt se stejným rozhraním → žádné `if (discount != null)`. |
| Gateway | `DistanceGateway`, `SmsEmailGateway` | Obal kolem externího systému (mapy, SMS). |
| Mapper (externí data) | `DistanceMapper`, `MessageMapper` | Převod formátu externího API na doménové objekty. |
| Service Stub | `DistanceServiceStub`, `NotificationSenderStub` | Náhrada externí služby pro vývoj a demo; přepíná se STUB/GATEWAY. |
| DTO | `Domain/Dtos/Dtos.cs` | Data pro UI; entity BL neopouštějí. |

### 4.2 GoF vzory

| Vzor | Kde | Jak to vysvětlit |
|---|---|---|
| Singleton | `AppConfig.Instance`, `DbConnectionFactory.Instance`, `DocumentNumberGenerator.Instance` | Jedna konfigurace, jedna továrna spojení, jedno číslování dokladů (čítač je v úložišti, takže přežije restart). |
| Abstract Factory | `IDataStoreFactory` → `SqlDataStoreFactory`, `JsonDataStoreFactory`; volba v `RepositoryFactory` | Továrna vytváří celou rodinu objektů (Unit of Work se všemi repozitáři) pro zvolené úložiště. |
| Factory Method | `RouteTaskCreator.CreateTask()` → `DeliveryTaskCreator`, `PickupTaskCreator` | Plánovač jízd pracuje s abstraktním tvůrcem, konkrétní typ úkolu určí potomek (ne `switch`). |
| Strategy | `IDeliveryEstimateStrategy` (3), `IShippingPriceStrategy`, `IDiscountPolicy` | Tři větve UC-01 = tři strategie výpočtu termínu; `DeliveryEstimator` vybere podle stavu skladu. |
| Observer | `DomainEventPublisher` + `AuditObserver`, `OwnerNotificationObserver`, `CustomerNotificationObserver` | Služba jen vyhlásí událost; audit, notifikace vlastníkovi a SMS zákazníkovi řeší pozorovatelé. |
| Command | `Console/Commands/Commands.cs` | Akce konzole (F5, F8, naložení…) jsou objekty; `CommandExecutor` je spustí a vede historii a audit. |
| Facade | aplikační služby (`OrderService`…) | UI volá jednu metodu místo práce s desítkami doménových tříd. |
| Template Method | `RouteTaskMapperBase` (a `ApplicationService.Run/Complete`) | Předek definuje postup mapování a potomci doplní jen specifické kroky. |

---

## 5. Pět hlavních UC v kódu

### 5.1 UC-01 Vytvoření objednávky zákazníkem (web)

| Krok | Co se děje | Kód |
|---|---|---|
| podmínky | přihlášení, košík, adresa, telefon | `kosik.html` (`requireLogin`), `Cart` v `localStorage` |
| 1 | odeslání požadavku na kalkulaci | `POST /api/orders/quote` → `OrderService.CreateQuote` |
| 2 | vzdálenost adresy | `IDistanceService.GetDistance` (Stub/Gateway), max 100 km |
| 3 | kontrola skladu | `Inventory.CheckProducts` → `StockScenario` |
| 4 | termín + cena, rekapitulace | `DeliveryEstimator` (strategie), `PriceCalculator`; kalkulace uložená v `QuoteCache` na 30 min; `rekapitulace.html` |
| 5 | závazné potvrzení | `POST /api/orders` → `OrderService.PlaceOrder` |
| 6 | uložení, rezervace, číslo | znovu kontrola skladu se zámkem `SELECT … FOR UPDATE`; `Order.Confirm`, `Product.Reserve`, `uow.Commit`; `potvrzeni.html` |

- **Alt. B (chybí výrobky, suroviny jsou):** strategie `ProductionNeededEstimate`; objednávka `VeVyrobe`, rezervuje se, co je, na zbytek vznikne `ProductionTask` (`VeFronte`).
- **Alt. A (chybí i suroviny):** `MaterialNeededEstimate` (+ dodací lhůta dodavatele + 1 den); objednávka `CekaNaMaterial`, úkoly výroby, `SupplyPlanner` vytvoří návrh `SupplyRequest` (chybějící + minimum, na 100 kg); vlastník dostane notifikaci.
- **3.5a zrušení:** tlačítko Zrušit na rekapitulaci, nic se neuloží (kalkulace je jen v paměti).
- **Pojistka souběhu:** pokud se sklad mezi kalkulací a potvrzením změnil tak, že je horší scénář nebo pozdější termín, potvrzení se odmítne a zákazník musí udělat novou kalkulaci.
- **Stav po ukončení:** `orders` (nový řádek), `order_items`, `sequences`, `products.reserved_kg`; alt. `production_tasks`; alt. A `supply_requests` + `supply_request_items`, `notifications`; vždy `audit_logs` (`ORDER_CREATED`).
- **Totéž z konzole:** Vlastník → 3 Objednávky → N (telefonická objednávka) volá stejné `CreateQuote` + `PlaceOrder` → důkaz, že BL nezávisí na UI.

### 5.2 UC-14 Ukončení výroby a naskladnění (konzole, operátor)

| Krok | Kód |
|---|---|
| 1 detail probíhající výroby | `OperatorScreens` → `ProductionService.GetActiveTask` |
| 2 F5 Dokončit, předvyplněno plánované množství | `FinishProductionCommand` |
| 3 potvrzení a kontrola množství (0 < x ≤ plán) | `ProductionTask.Finish` → `FinishResult` |
| 4 naskladnění výrobků, odpis rezervovaných surovin | `Product.AddStock`, `RawMaterial.ConsumeReserved` |
| 5 rezervace pro objednávku, případně „Připraveno k závozu“ | `Product.Reserve`, `Order.TryMarkReadyForDelivery(openTasks)` |
| 6 souhrn změn | `CommandExecutor` vypíše „Změny v úložišti“ |

- **Alt. (méně kvůli vadnému dřevu):** operátor přepíše množství; odepíše se celá rezervace surovin, ztráta jde do auditu (`PRODUCTION_LOSS`), `CreateRemainder` vytvoří nový úkol s prioritou `Vysoka`, objednávka zůstává `VeVyrobe`.
- **Stav po ukončení:** `production_tasks` (Dokonceno, actual_kg, finished_at), `products.stock_kg/reserved_kg`, `raw_materials.stock_kg/reserved_kg`, `machines.status = Volny`, `orders.status`; alt. nový `production_tasks`; `audit_logs`.

### 5.3 UC-15 Nahlášení poruchy nebo zdržení stroje

| Krok | Kód |
|---|---|
| 1 F8 | `ReportFaultCommand` |
| 2–3 výběr typu, popis | `FaultType` (FatalniPorucha / ZasekMaterialu / Jine) |
| 4 stroj Porucha, úkol Pozastaveno | `Machine.ReportBreakdown`, `ProductionTask.Pause` |
| 5 ohrožené objednávky | `Order.MarkAtRisk` – navázaná objednávka, a pokud není jiný funkční stroj stejného typu, i objednávky dalších úkolů tohoto typu |
| 6 notifikace vlastníkovi | `MachineBreakdownEvent` → `OwnerNotificationObserver` |

- **Alt. (zásek):** minuty 1–480 → `FaultLog` + `ProductionTask.Delay` posune odhad konce; žádná notifikace.
- **Stav po ukončení:** `fault_logs` (nový řádek); hlavní: `machines.status = Porucha`, `production_tasks.status = Pozastaveno`, `orders.at_risk = true`, `notifications`; alt.: `production_tasks.estimated_end`; `audit_logs` (`FAULT_REPORTED`).
- **Navazuje UC-23** (Obnovit provoz stroje): stroj zpět, úkol pokračuje s posunutým koncem o dobu poruchy, ohrožení se zruší; přepočet termínů = UC-21.

### 5.4 UC-17 Potvrzení naložení surovin od dodavatele (řidič)

| Krok | Kód |
|---|---|
| 1–2 detail úkolu „Naložit suroviny“ s řádky | `LogisticsService.GetTask`, `PickupTask.Lines` |
| 3 potvrzení plného množství (Enter u každé suroviny) | `ConfirmLoadingCommand` |
| 4 úkol „Na cestě“, požadavek „Naloženo“ | `PickupTask.ConfirmLoaded` → `SupplyRequest.MarkLoaded` |
| 5 očekávaný příjem | `PickupTaskLine.LoadedKg`; požadavek ve stavu „Naloženo“ se v přehledu skladu počítá do sloupce „očekáváno“ |

- **Alt. (dodavatel neměl vše):** řidič přepíše množství (0 ≤ x ≤ objednáno); systém spočítá `volný sklad + naloženo` proti potřebě čekající výroby (`Inventory.QueuedDemand`); při nedostatku varování vlastníkovi a nový návrh `SupplyRequest` na chybějící množství (zaokrouhleno na 100 kg). Pokud výroba ohrožena není, jen se to zobrazí.
- Podmínka: trasa musí být zahájená (menu řidiče 2).
- **Stav po ukončení:** `route_tasks.status = NaCeste`, `pickup_task_lines.loaded_kg`, `supply_requests.status = Nalozeno`; alt. `notifications`, nový `supply_requests` (Navrh); `audit_logs` (`LOADING_CONFIRMED`, `LOADING_SHORTAGE`).
- **Navazuje UC-22** (příjezd): `RawMaterial.Receive` přičte naložené kg do skladu, úkol `Splneno`, požadavek `Naskladneno`, objednávky čekající na materiál, jejichž potřebu teď sklad pokryje, přejdou do `VeVyrobe`.

### 5.5 UC-19 Nahlášení zpoždění na trase (řidič)

| Krok | Kód |
|---|---|
| 1–2 zadání minut (1–600) | `ReportDelayCommand` |
| 3 posun všech nedokončených zastávek | `DailyRoute.ApplyDelay` |
| 4 kontrola pracovní doby rozvozu 7:00–16:00 | `WorkingHours.Delivery.Contains` |
| 5 zpráva dotčeným zákazníkům | `RouteDelayedEvent` → `CustomerNotificationObserver` → `INotificationSender` |

- **Alt. (doručení dnes nelze):** zastávky, které by skončily po 16:00, dostanou stav `Presunuto` a datum dalšího pracovního dne (`DailyRoute.Remove`), objednávka se vrátí do `PripravenoKZavozu` s novým termínem (`Order.ReturnFromRoute`), trasa se přečísluje; řidič vidí „Doručení dnes není možné“; vlastník notifikaci, zákazníci zprávu. Přesunuté objednávky zařadí další generování plánu.
- **Stav po ukončení:** `route_tasks.planned_time`, `communication_logs` (každá zpráva); alt. `route_tasks.status = Presunuto` + `postponed_to`, `orders.status/estimated_delivery`, `notifications`; `audit_logs` (`DELAY_REPORTED`, `DELIVERY_POSTPONED`).
- Demo: ridic2 má zastávky 13:00 / 14:10 / 15:20; zpoždění 20 min = hlavní průběh, 60 min = alternativa (15:20 + 60 = 16:20).

---

## 6. Business pravidla (jak jsou v kódu)

| Pravidlo | Hodnota | Kde |
|---|---|---|
| Interní jednotka | kg; objednávka = počet prodejních jednotek × kg/jednotka | `Product.WeightOf` |
| Volné množství | sklad − rezervováno | `AvailableKg` |
| Doprava | zdarma do 10 km, pak 25 Kč/km (zaokrouhleno na celé km) | `DistanceShippingStrategy` |
| Sleva | 5 % ze zboží nad 2 000 kg, jinak `NoDiscount` | `PriceCalculator.DiscountFor` |
| Validace objednávky | množství kladné celé, celkem ≤ 20 000 kg, vzdálenost ≤ 100 km, adresa (PSČ 5 číslic) a telefon povinné, poznámka ≤ 500 znaků | `Order`, `Address` |
| Pracovní dny | Po–Pá, svátky se neřeší | `WorkCalendar` |
| Výroba | 6:00–14:00 = 8 h/den; výkon stroje kg/h (štípačka 800, lis 300, peletovací linka 400) | `WorkingHours`, `Machine` |
| Termín – vše skladem | další pracovní den | `InStockEstimate` |
| Termín – nutná výroba | dnes + ⌈hodiny výroby / 8⌉ + dny fronty stejného typu + 1 pracovní den | `ProductionNeededEstimate`, `EstimateContext.ProductionDays` |
| Termín – chybí surovina | navíc (max. dodací lhůta dodavatele + 1) pracovních dní | `MaterialNeededEstimate` |
| Rozvoz | 7:00–16:00, 50 km/h, zastávka 30 min, min. 10 min jízdy, vůz 10 000 kg | `WorkingHours`, `RouteScheduler`, `DailyRoute` |
| Zásek stroje | 1–480 min | `FaultLog` |
| Zpoždění trasy | 1–600 min | `DailyRoute.ApplyDelay` |
| Výtěžnost | 1 kg suroviny = 1 kg výrobku | `Product.RequiredRawMaterials` |
| Doobjednávka | chybějící + doplnění do minima, nahoru na 100 kg | `Inventory.ProposedOrderKg`, `Kg.CeilTo100` |
| Heslo | min. 8 znaků | `PasswordHasher.EnsureStrong` |
| Kalkulace UC-01 | platí 30 minut | `QuoteCache.Validity` |

---

## 7. Odpovědi na otázky z návrhu – kolo 1

Čísla odpovídají souboru `otazky_k_navrhu_IS.md`. U každé otázky je rozhodnutí a jak je to v hotovém kódu. **Odchylka** = implementace se liší od návrhu (souhrn v kap. 9).

### 7.0 Nalezené nesrovnalosti N1–N28 a jak jsou vyřešené

| # | Nesrovnalost | Řešení v implementaci |
|---|---|---|
| N1 | mobilní vs. konzolová aplikace | Všichni zaměstnanci používají konzoli (řidič na tabletu/notebooku ve voze). |
| N2 | objednávku zadává vlastník vs. zákazník | Zákazník na webu (UC-01); vlastník telefonicky v konzoli (UC-06), volá stejnou BL. |
| N3 | 3 vs. 5 UC | Detailně implementováno 5 UC: 01, 14, 15, 17, 19 (+ podpůrné). |
| N4 | odpis surovin při zahájení vs. dokončení | UC-13 suroviny **rezervuje**, UC-14 je **odepíše**. |
| N5 | chybí UC pro naskladnění dovezených surovin | Nový UC-22 Potvrzení příjezdu (`LogisticsService.ConfirmArrival`). |
| N6 | stavy úkolu jízdy | `Planovano → NaCeste → Splneno` (+ `Presunuto`, `Zruseno`); UC-17 končí `NaCeste`. |
| N7 | sklad popsán 3× jinak | Atributy na `Product` a `RawMaterial` (`StockKg`, `ReservedKg`, `MinStockKg`); očekávaný příjem = `pickup_task_lines.loaded_kg`. |
| N8 | tabulky z A2 bez tříd | Doplněné třídy: `Supplier`, `SupplyRequest(+Item)`, `FaultLog`, `CommunicationLog`, `DailyRoute`/`RouteTask`…; tabulky anglicky. |
| N9 | ProductionTask bez produktu/množství/priority | Doplněno: `Product`, `PlannedKg`, `ActualKg`, `Priority`, `Machine`, `Operator`, `Order?`, časy. |
| N10 | rozměry nábytku u položky | Dostaly smysl: `LogDimensions` (délka polen, šířka štěpiny) a `DeliveryConfiguration` (balení, vlhkost, poznámka). |
| N11 | produkt bez ceny, receptura bez poměru | `Product.Price`, `Description`, `SaleUnit`, `UnitWeightKg`; `RecipeItem.SharePercent`. |
| N12 | bříza a piliny | Suroviny jen Smrk, Buk, Dub. |
| N13 | jednotky | Interně kg; prodejní jednotky „1 prms“, „balení 10 kg“, „pytel 15 kg“. |
| N14 | objednávka bez adresy | `Order.DeliveryAddress` (Embedded Value), `ContactPhone`, `Note`. |
| N15 | chybí registrace/přihlášení/katalog | UC-26, 27, 28; heslo + sůl v `UserAccount`. |
| N16 | .NET 10 vs 8 | Jednotně .NET 10. |
| N17 | Repository jako GoF, chybí Domain Model | Repository = EAA; doménová logika = Domain Model; DAL = Data Mapper. |
| N18 | JSON jako cache | JSON je plnohodnotné přepínatelné úložiště. |
| N19 | chybný součet velikostí | Přepočteno ve finálním návrhu (kap. 12 návrhu, ≈ 41,6 MiB/rok). |
| N20 | chybí UML diagramy | Kresleno v artefaktech (PlantUML ve finálním návrhu). |
| N21 | „Systém“ jako aktor | Odstraněno. |
| N22 | UC-01 3 větve vs. 1 alternativa | Text i kód mají 3 větve (3 strategie). |
| N23 | „zastaví odpočty“ v UC-15 | Krok 5: objednávky `AtRisk`, termín „se upřesňuje“. |
| N24 | čí pracovní doba | Pracovní doba rozvozu firmy 7:00–16:00. |
| N25 | Factory Method bez hierarchie | `RouteTask` → `DeliveryTask`/`PickupTask`, `RouteTaskCreator` → potomci. |
| N26 | Razor Pages vs. zákaz MVC | Minimal API + statické HTML/JS. |
| N27 | „Připraveno k závozu“ u více položek | Až když objednávka nemá žádný otevřený úkol výroby (`TryMarkReadyForDelivery(openTasks)`). |
| N28 | přepočet objednávek vs. bodů trasy | UC-19 přepočítá body trasy; dopad na další objednávky řeší UC-21. |

### 7.1 Vize a rozsah

- **1.1** Systém „IS Dřevovýroba“, web „Dřevovýroba e-shop“.
- **1.2** Výroba polínek, briket a pelet ze smrku, buku a dubu, dovoz dřeva od dodavatelů vlastními řidiči, rozvoz zákazníkům. Osobní odběr ani prodej surového dřeva není.
- **1.3** 1 provozovna, 3 stroje (štípačka 800 kg/h, briketovací lis 300 kg/h, peletovací linka 400 kg/h), 2 vozy (kapacita 10 t, jen konstanta), 5 zaměstnanců.
- **1.4** Do 3 let 2. provozovna, až 15 zaměstnanců a 2 000 zákazníků; architektura to unese (jen silnější DB server).
- **1.5** Implementováno 5 UC: 01, 14, 15, 17, 19 (+ podpůrné 02, 03, 05, 06, 08, 09, 11–13, 16, 18, 20–24, 26–28).
- **1.6** Artefakty se smí upravit podle skutečnosti; změny jsou v tabulce Z1–Z16 finálního návrhu.
- **1.7** Ano: ~500 zákazníků, ve špičce 10–15 na webu, 5 zaměstnanců v konzoli.
- **1.8** Platby a fakturace nejsou (dobírka).

### 7.2 Aktéři, rozhraní, přihlašování

- **2.1** Konzole pro vlastníka, operátory a řidiče; web jen pro zákazníky.
- **2.2** Konzole, přehledná a s Diagnostikou pro ukázku vzorů.
- **2.3** Jedna konzolová aplikace, menu podle role po přihlášení (`Program.cs`). Vlastník navíc může do menu operátora (9) a řidiče (R).
- **2.4** Katalog a košík bez přihlášení; před kalkulací objednávky je nutné přihlášení (`requireLogin()` v `kosik.html`, na serveru `Require(user, Customer)`).
- **2.5** Ano, jako UC-26 Registrace, UC-27 Přihlášení, UC-28 Katalog a košík (číslování na konec, viz R11).
- **2.6** Ano, login + heslo; heslo SHA-256 se solí.
- **2.7** Ano, abstraktní `UserAccount` → `Customer`, `Employee`; v DB Class Table Inheritance.
- **2.8** Role `Customer`, `Owner`, `Operator`, `Driver`; vlastník smí vše (`AuthorizationService.Require` propustí Ownera vždy).
- **2.9** Aktor Čas = `TimeActorService` (web, každých 60 min) + ruční spuštění v menu vlastníka 7.
- **2.10** Mapová služba a SMS/E-mail brána jako sekundární `<<system>>` aktoři; v kódu Gateway + Service Stub + Mapper.

### 7.3 Use-Case diagram a seznam UC

- **3.1** Web: UC-26, 27, 28, **01**, 02, 03. Konzole: UC-27, **14, 15, 17, 19** + 05, 06, 08, 09, 11, 12, 13, 16, 18, 20, 21, 22, 23, 24. UC-01 i z konzole (telefonická objednávka).
- **3.2** Jeden UML UC diagram s hranicí systému, include/extend, `<<CRUD>>` (PlantUML ve finálním návrhu).
- **3.3** Číslování 01–21 zůstává, nové 22–28.
- **3.4** UC-06 obsahuje telefonickou objednávku vlastníkem, která volá stejné `OrderService.CreateQuote` + `PlaceOrder` jako web (`OwnerScreens.PhoneOrder`). Zákazník může být i bez účtu (`FindOrCreateUnregistered`).
- **3.5** 01 include 27 a 29 (výpočet termínu), 06 include 29, 08 extend 01, 21 extend 15 a 19, 22 navazuje na 17, 23 na 15.
- **3.6** „Systém“ z účastníků odstraněn.
- **3.7** Přidány 22 Příjezd a naskladnění, 23 Obnovení stroje, 24 Notifikace, 25 Správa dodavatelů (jen v diagramu).
- **3.8** UC-05: přehled zásob produktů i surovin (sklad / rezervováno / volné / očekáváno / minimum) a ruční korekce s povinným důvodem → audit `STOCK_ADJUSTED` (`InventoryService.AdjustStock`). Sklad nesmí klesnout pod rezervaci.
- **3.9** Plán generuje systém tlačítkem G v menu Plán jízd (`LogisticsService.GeneratePlan`). **Odchylka:** ruční úprava pořadí/řidiče vlastníkem není implementovaná.
- **3.10** UC-11: vlastník změní prioritu úkolu ve frontě (`ProductionService.SetPriority`, menu 6).
- **3.11** UC-18: úkol `Splneno`, objednávka `Doruceno`, `Product.ShipReserved` odepíše rezervovaný výrobek.
- **3.12** UC-02 (seznam + detail) i UC-03 (profil) jsou na webu implementované.

### 7.4 UC-01

- **4.1** Aktor Zákazník; vlastník totéž v UC-06.
- **4.2** Podmínky: přihlášen, ≥ 1 položka, adresa a telefon.
- **4.3** Košík v `localStorage` prohlížeče (`Cart` v `app.js`); v BL vzniká objednávka až při kalkulaci jako neuložený koncept (`OrderDraft`).
- **4.4** `IDistanceService`: `DistanceServiceStub` (tabulka měst) nebo `DistanceGateway` → `FakeMapApi` → `DistanceMapper`. **Odchylka:** vlastník km ručně nezadává, telefonická objednávka používá stejnou službu.
- **4.5** Ano, volné = sklad − rezervováno (`AvailableKg`).
- **4.6** Ano, rezervace při potvrzení (`Product.Reserve`), odpis při doručení (`ShipReserved`).
- **4.7** Vše skladem = další pracovní den (D+1); čas jízdy km / 50 km/h; zákazník vidí jen datum.
- **4.8** Ano, tři větve = tři strategie (kap. 5.1).
- **4.9** Ano, pro každý chybějící produkt `ProductionTask` navázaný na objednávku (`PlaceOrder`).
- **4.10** Suroviny se rezervují až při zahájení výroby (UC-13). Při objednávce se jen kontroluje dostupnost – a to včetně surovin, které „zablokují“ úkoly už čekající ve frontě (`Inventory.QueuedDemand`).
- **4.11** Vznikne `SupplyRequest` ve stavu `Navrh`; vlastník ho v UC-08 potvrdí (`Potvrzeno`). **Odchylka:** úkol vyzvednutí pro řidiče nevznikne hned při potvrzení, ale při generování plánu jízd (UC-09) přes `PickupTaskCreator`.
- **4.12** Každá surovina má výchozího dodavatele (`RawMaterial.DefaultSupplier`); návrhy se slučují podle dodavatele (`SupplyPlanner`).
- **4.13** Chybějící + doplnění do minima, nahoru na 100 kg.
- **4.14** Dovoz = max. `LeadTimeDays` dodavatelů + 1 den; výroba = kg / výkon stroje / 8 h (+ fronta); dovoz k zákazníkovi + 1 den.
- **4.15** Zákazník zvolí Zrušit → nic se neuloží (kalkulace je jen v `QuoteCache`).
- **4.16** Stav po ukončení používá anglické tabulky (kap. 5.1).
- **4.17** Poznámka k objednávce (max. 500 znaků) a poznámka k vykládce (v `DeliveryConfiguration`) ano; obchodní podmínky ne.
- **4.18** Množství > 0, celkem ≤ 20 000 kg, vzdálenost ≤ 100 km.

### 7.5 Výroba (UC-12, UC-13)

- **5.1** UC-13 je implementovaný (menu operátora 2) + demo data s běžící výrobou.
- **5.2** **Odchylka:** fronta se řadí: probíhající úkol, pak priorita (Vysoká první), pak datum vzniku úkolu. Termín objednávky se při řazení nepoužívá.
- **5.3** Operátor si vybírá úkol z fronty pro svůj stroj.
- **5.4** Po přihlášení si operátor vybere stroj (lze změnit volbou 5); stroj je v hlavičce.
- **5.5** `Product.Type` = `Machine.ProductionType`; fronta se filtruje podle typu stroje.
- **5.6** Max. 1 probíhající úkol na stroj (`GetActiveOnMachine`, `Machine.Occupy`).
- **5.7** **Odchylka:** při nedostatku surovin se zahájení odmítne s hláškou (`RawMaterial.Reserve` → `DomainException`); požadavek na doskladnění se nevytvoří automaticky (vytvoří ho UC-20 nebo už existuje z UC-01).

### 7.6 UC-14

- **6.1** Konzole zobrazí aktivní úkol zvoleného stroje automaticky (menu 3).
- **6.2** Předvyplněno plánované množství, Enter potvrdí, nebo operátor přepíše.
- **6.3** Ne, max = plán (`ProductionTask.Finish`).
- **6.4** Odepíše se celá rezervace surovin, ztráta do auditu `PRODUCTION_LOSS`.
- **6.5** Z receptury (`RecipeItem.SharePercent`), výtěžnost 1:1.
- **6.6** UC-13 rezervuje, UC-14 odepíše (`ConsumeReserved`).
- **6.7** Ano, `CreateRemainder`: stejný produkt a objednávka, rozdíl kg, priorita Vysoká.
- **6.8** Až když objednávka nemá žádný otevřený úkol výroby.
- **6.9** Úkol bez objednávky (doplnění minima) jen naskladní.
- **6.10** Ne, objednávka „Připraveno k závozu“ vstoupí do dalšího generování plánu (UC-09).
- **6.11** Ano (kap. 5.2).

### 7.7 UC-15

- **7.1** `FaultType`: FatalniPorucha, ZasekMaterialu, Jine (chová se jako zásek).
- **7.2** Úkol `Pozastaveno`, stroj `Porucha`, suroviny zůstávají rezervované.
- **7.3** Ne, automatické přesouvání není.
- **7.4** `Notification` v DB + zobrazení v konzoli vlastníka (počet nepřečtených v menu, UC-24); vytváří Observer.
- **7.5** Navázané objednávky `AtRisk = true`; zákazník na webu vidí „Termín se upřesňuje“; UC-21 je při poruše nepřepočítává, jen označí. Po opravě (UC-23) se příznak zruší.
- **7.6** Posune se jen konec aktuálního úkolu; dopad na termíny řeší UC-21.
- **7.7** 1–480 min.
- **7.8** Ano, jedna třída `FaultLog` (stroj + úkol).
- **7.9** Stroj: `Volny`, `VProvozu`, `Porucha`; úkol má vlastní `Pozastaveno`.
- **7.10** Diagram aktivit překreslen v artefaktech.

### 7.8 UC-17

- **8.1** Z potvrzeného `SupplyRequest`; `PickupTask` vytvoří `PickupTaskCreator` při generování plánu.
- **8.2** Jeden úkol = jeden dodavatel, více řádků (`PickupTaskLine`).
- **8.3** Příjezd na lokaci se neověřuje.
- **8.4** `Planovano → NaCeste → Splneno`; UC-17 končí `NaCeste`, `Splneno` až UC-22.
- **8.5** Naložené množství je v `pickup_task_lines.loaded_kg` (tabulka `Sklad_OcekavanePrijmy` není). Přehled skladu (UC-05) ukazuje u surovin sloupec „očekáváno“ = množství z potvrzených a naložených požadavků, u výrobků = plánovaná výroba.
- **8.6** Ano, UC-22 v menu řidiče (detail úkolu → příjezd na sklad).
- **8.7** Naloženo + volný sklad proti potřebě surovin čekajících úkolů výroby podle receptur.
- **8.8** Notifikace + nový `SupplyRequest` (Navrh) na chybějící množství.
- **8.9** Ne, 0 ≤ naloženo ≤ objednáno.
- **8.10** Diagram aktivit opraven v artefaktech.

### 7.9 UC-19

- **9.1** Ano: trasa `Probiha` a aspoň jedna nedokončená zastávka.
- **9.2** UC-19 posune body trasy; další objednávky řeší UC-21.
- **9.3** Každý zbývající bod `+ zpoždění`.
- **9.4** Pracovní doba rozvozu firmy 7:00–16:00 (`WorkingHours.Delivery`).
- **9.5** `INotificationSender`: Stub (log + seznam odeslaných zpráv) / Gateway (`FakeSmsApi`); kanál SMS, když má zákazník telefon, jinak e-mail; každá zpráva = `communication_logs`.
- **9.6** Zastávka `Presunuto` s `postponed_to`, objednávka zpět `PripravenoKZavozu` s novým termínem; další generování plánu (UC-09) ji zařadí.
- **9.7** Po–Pá, svátky se neřeší.
- **9.8** `Presunuto` + audit `DELIVERY_POSTPONED` + notifikace vlastníkovi + `communication_logs`.
- **9.9** Ano, posunou se i vyzvednutí surovin (zprávu zákazník nedostane).
- **9.10** 1–600 min.

### 7.10 Doménový model

- **10.1** Finální třídy: `UserAccount`, `Customer`, `Employee`, `Supplier`, `RawMaterial`, `RecipeItem`, `Product`, `Order`, `OrderItem`, `Machine`, `ProductionTask`, `FaultLog`, `SupplyRequest`, `SupplyRequestItem`, `DailyRoute`, `RouteTask`, `DeliveryTask`, `PickupTask`, `PickupTaskLine`, `Notification`, `CommunicationLog`, `AuditLog` + hodnotové objekty.
- **10.2** Kód anglicky (třídy, atributy, tabulky snake_case), UI a dokumentace česky. Hodnoty výčtů stavů jsou česky bez diakritiky (`Prijato`, `VeVyrobe`) kvůli shodě s A2.
- **10.3** Jen fyzická osoba.
- **10.4** `Address(Street, City, Zip)` jako Embedded Value v `customers`, `orders`, `suppliers`.
- **10.5** Jedna adresa v profilu + adresa doručení na objednávce.
- **10.6** Order má: `Number`, `Customer`, `DeliveryAddress`, `ContactPhone`, `Note`, `GoodsPrice`, `ShippingPrice`, `Discount`, `TotalPrice`, `DistanceKm`, `EstimatedDelivery`, `Status`, `AtRisk`, `CreatedByEmployeeId`.
- **10.7** Technické `Id` + obchodní číslo `OBJ-RRRR-NNNN` / `PR-RRRR-NNN` ze Singletonu `DocumentNumberGenerator` (čítač v `sequences`).
- **10.8** Atributy na `Product`/`RawMaterial`; pohyby v auditu.
- **10.9** Smrk, Buk, Dub.
- **10.10** Ano (`Price`, `Description`, `UnitWeightKg`, `Active`); výkon je na stroji.
- **10.11** `RecipeItem(RawMaterial, SharePercent)`; „Brikety smrk/dub“ = 60/40.
- **10.12** `LogDimensions` (jen polínka, jinak chyba) a `DeliveryConfiguration` (jsonb).
- **10.13** `OrderItem`: množství, cena v době objednávky, produkt; Dependent Mapping.
- **10.14** Ano, všechny atributy doplněny.
- **10.15** Výkon `CapacityKgPerHour` na stroji.
- **10.16** `DailyRoute` 1 ◆ * `RouteTask` (abstraktní) ← `DeliveryTask`, `PickupTask`.
- **10.17** Vozidlo se nemodeluje (kapacita = konstanta 10 000 kg).
- **10.18** Supplier: název, adresa, telefon, km, dodací lhůta; vazba „výchozí dodavatel suroviny“ 1:N.
- **10.19** Násobnosti podle návrhu (kompozice Order–OrderItem, DailyRoute–RouteTask, SupplyRequest–Item, Product–RecipeItem).
- **10.20** Diagram tříd v PlantUML (artefakty).
- **10.21** Nemaže se fyzicky; produkty a zaměstnanci mají `Active`. Mazání v UI není.

### 7.11 Stavy

- **11.1** Order: `Prijato | VeVyrobe | CekaNaMaterial → PripravenoKZavozu → NaCeste → Doruceno`, `Zruseno` z kteréhokoli stavu před `NaCeste`; `NaCeste → PripravenoKZavozu` při přesunu (UC-19 alt).
- **11.2** Vlastník webové objednávky neschvaluje.
- **11.3** ProductionTask `VeFronte → Probiha ⇄ Pozastaveno → Dokonceno`, `Zruseno`.
- **11.4** SupplyRequest `Navrh → Potvrzeno → Nalozeno → Naskladneno`, `Zruseno`.
- **11.5** DailyRoute `Planovano → Probiha → Dokonceno`.
- **11.6** Stavový diagram Order v A5.
- **11.7** Ano, přechody hlídají entity (`EnsureTransition` / `Change` → `DomainException`). Vzor State se nepoužil.

### 7.12 Business pravidla

- **12.1** Vše v kg; prodejní jednotky prms (450/400 kg), balení 10 kg, pytel 15 kg.
- **12.2** Ceny s DPH v CZK, DPH se neřeší odděleně.
- **12.3** 0 Kč do 10 km, pak 25 Kč/km (Strategy).
- **12.4** 5 % nad 2 000 kg, jinak `NoDiscount`.
- **12.5** Výroba 6–14, rozvoz 7–16, Po–Pá, vůz 10 t – konstanty v `WorkingHours` a `DailyRoute`.
- **12.6** **Odchylka:** UC-20 i UC-21 spouští `TimeActorService` společně každých 60 minut (nastavitelné), ne UC-20 denně v 6:00; ručně menu vlastníka 7.
- **12.7** Produkt pod minimem → `ProductionTask`, surovina → `SupplyRequest` (Navrh) + notifikace; duplicitní nevznikají.
- **12.8** Celá operace v jedné UoW a transakci; v SQL `SELECT … FOR UPDATE` na řádky produktů a opakovaná kontrola skladu při potvrzení; v JSON souborový zámek po celou UoW. Optimistic Offline Lock není.

### 7.13 Odhad uživatelů a dat

- **13.1** Ano.
- **13.2** Objednávky 5 000/rok, úkoly výroby ~5 000, úkoly jízd ~7 500.
- **13.3** Přepočteno (původní chyba 22 089 vs. 19 089 KiB).
- **13.4** Velikost entity v B, součty v KiB a MiB (1 KiB = 1 024 B).
- **13.5** Tabulka doplněna o nové entity: celkem ≈ 41,6 MiB/rok, za 5 let ≈ 210 MiB → stačí jeden relační server.
- **13.6** Audit i logy se nemažou (bez omezení).

### 7.14 Technologie

- **14.1** .NET 10 (SDK 10, LTS).
- **14.2** VS Code + C# Dev Kit, solution `Drevovyroba.slnx`.
- **14.3** PostgreSQL 16, ADO.NET (Npgsql), parametrizované dotazy, bez EF a Dapperu.
- **14.4** Minimal API + statické HTML/JS (varianta B).
- **14.5** Konzole referencuje BL+DAL přímo a připojuje se k DB / JSON složce.
- **14.6** Reálně Ubuntu + Kestrel za Nginx; na prezentaci vše na jednom Windows PC.
- **14.7** PostgreSQL v Dockeru (`db/docker-compose.yml`); záloha = JSON úložiště; `publish.ps1` dělá self-contained `.exe`.
- **14.8** HW/SW požadavky podle finálního návrhu (kap. 13).

### 7.15 Úložiště a datová vrstva

- **15.1** Přepínatelné úložiště: stejné rozhraní BL, dvě implementace DAL, volba Abstract Factory podle `Storage` / `--storage`.
- **15.2–15.3** JSON pokrývá všechny entity; web i konzole fungují s oběma.
- **15.4** Jeden soubor na tabulku, zápis temp → rename, čítače v `_sequences.json`.
- **15.5** SQL `serial`, JSON čítač; `Id` v `BaseEntity`.
- **15.6** JSON, ne XML.
- **15.7** JSON zapisuje vše až při `Commit()`; při chybě před uložením se nezapíše nic (best effort – mezi soubory není skutečná transakce).
- **15.8** **Odchylka:** `schema.sql` ano, ale demo data vkládá C# `DemoDataSeeder` (relativně k dnešku, stejně pro SQL i JSON) místo `seed.sql`.
- **15.9** Anglické tabulky snake_case.
- **15.10** `route_tasks` = STI, `user_accounts` + `customers`/`employees` = CTI.

### 7.16 EAA vzory

- **16.1** Domain Model + Service Layer.
- **16.2** Data Mapper; rozhraní repozitářů v BL. Table Data Gateway se nepoužil (jen čítač dokladů je udělaný jako gateway `SqlSequenceGateway`).
- **16.3** Rozhraní v `Domain/Persistence/Repositories.cs`, implementace v DAL.
- **16.4** `IUnitOfWork` v BL, `SqlUnitOfWork`/`JsonUnitOfWork` v DAL; používají ji všechny zápisy.
- **16.5** Identity Map v rámci jedné UoW.
- **16.6** Lazy Load `Order.Customer`, `Product.Recipe` přes `Func` delegát (doména nezná DAL).
- **16.7** Všech 6: Identity Field, FK Mapping, Association Table Mapping, Dependent Mapping, Embedded Value, Serialized LOB.
- **16.8** `BaseEntity` (+ `ApplicationService`, mapper base třídy).
- **16.9** `Money`, `Address`, `Quantity`, `LogDimensions`, `DistanceQuote`, `DeliveryEstimate`.
- **16.10** `NoDiscount`.
- **16.11** Inheritance Mappers `RouteTaskMapperBase` + potomci (SQL i JSON).
- **16.12** Gateway + Stub + Mapper pro vzdálenost i zprávy, přepínač STUB/GATEWAY (konfigurace i Diagnostika 2).
- **16.13** DTO mezi UI a BL.
- **16.14** Optimistic Offline Lock jen zmínit, neimplementován.

### 7.17 GoF vzory

- **17.1** Repository přesunut do EAA.
- **17.2** Strategy: 3 strategie termínu, doprava, sleva.
- **17.3** Factory Method `RouteTaskCreator`.
- **17.4** Observer: `DomainEventPublisher` + 3 pozorovatelé. Pozorovatelé zapisují do téže UoW (audit/notifikace jsou atomické s operací), skutečné odeslání SMS až po commitu (`AfterCommit`).
- **17.5** Singleton `AppConfig`, `DbConnectionFactory`, `DocumentNumberGenerator`.
- **17.6** Facade = aplikační služby.
- **17.7** Command: `ICommand`, `CommandExecutor` (historie + audit `CONSOLE_COMMAND`), konkrétní příkazy pro F5, F8, naložení, zpoždění atd.
- **17.8** State nepoužit.
- **17.9** Abstract Factory pro úložiště.
- **17.10** Template Method v mapperech; Adapter ne.

### 7.18 Bezpečnost

- **18.1** SHA-256 + 16 B náhodná sůl, porovnání v konstantním čase.
- **18.2** Ano, `CurrentUser` + `AuthorizationService.Require` v každé metodě fasády; zákazník vidí jen své objednávky (cizí → 403).
- **18.3** Customer: 01–03, 26–28; Operator: 12–15, 23; Driver: 16–19, 22; Owner: vše.
- **18.4** Audit: `ORDER_CREATED`, `ORDER_CANCELLED`, `ORDER_STATUS_CHANGED`, `STOCK_ADJUSTED`, `PRODUCTION_STARTED`, `PRODUCTION_FINISHED`, `PRODUCTION_LOSS`, `FAULT_REPORTED`, `MACHINE_REPAIRED`, `LOADING_CONFIRMED`, `LOADING_SHORTAGE`, `ARRIVAL_CONFIRMED`, `DELIVERY_CONFIRMED`, `DELAY_REPORTED`, `DELIVERY_POSTPONED`, `LOGIN_FAILED`, `CONSOLE_COMMAND`.
- **18.5** Validace v UI (HTML atributy, `Ui.ReadInt/ReadDecimal`) + rozhodující v BL (`DomainException`) + DB `CHECK`/FK.
- **18.6** `logs/app-RRRRMMDD.log`; uživatel dostane jen bezpečnou hlášku.
- **18.7** Cookie autentizace ASP.NET Core bez Identity frameworku.
- **18.8** HTTPS na `https://localhost:5081` (reálně Nginx); antiforgery token v hlavičce `X-CSRF-TOKEN`; cookie `HttpOnly`, `SameSite=Strict`.

### 7.19 Webové UI

- **19.1–19.2** Katalog, košík, profil; filtr hledání, typ, materiál, cena od–do.
- **19.3** Rekapitulace (s barevným pruhem podle scénáře a důvodem termínu), potvrzení s číslem, přihlášení, registrace.
- **19.4** UC-02 seznam + detail.
- **19.5** Množství v košíku lze měnit.
- **19.6** `Order.ContactPhone`, předvyplněno z profilu.
- **19.7** **Odchylka:** vlastní CSS ve stylu A4 místo Bootstrapu.

### 7.20 Konzolové UI

- **20.1** Číselné menu + F5/F8/ESC (a jako záloha klávesy D a P, protože terminál VS Code si F5 bere sám).
- **20.2** Všechny obrazovky existují (přihlášení, menu podle role, výběr stroje, fronta, množství, typ poruchy, plán jízd, naložení, zpoždění, notifikace).
- **20.3** Čeština, `Console.OutputEncoding = UTF8`.
- **20.4** Vlastník: notifikace, sklad, objednávky + telefonická objednávka, požadavky, plán jízd, výroba, aktor Čas, diagnostika, menu operátora a řidiče.

### 7.21–7.22 Artefakty 5 a 6

- **21.1–21.5** Diagram tříd BL, samostatný diagram DAL (1 SQL mapper, 1 JSON mapper, UoW, Identity Map, factory, DTO), sekvenční diagramy pro 5 UC s UI objektem a `alt` fragmenty, PlantUML, popis vzorů = kap. 4 tohoto dokumentu.
- **22.1** Komponenty: PL WebApp, ConsoleApp; BL Objednávky, Sklad, Výroba, Logistika, Notifikace, Uživatelé a bezpečnost; DAL SQL mappery, JSON mappery; Infrastruktura Externí služby, Logger; PostgreSQL, JSON soubory.
- **22.2** Reálné nasazení: prohlížeč → HTTPS → server (Nginx + Kestrel + BL + DAL, PostgreSQL); PC v kanceláři/dílně a tablet řidiče s konzolí → TCP 5432; demo na jednom notebooku.
- **22.3** JSON na serveru ve sdílené složce; v demu lokálně `data/json`.

### 7.23 Artefakt 7 – implementace

- **23.1** Struktura přesně podle návrhu (`Domain`, `Data.Sql`, `Data.Json`, `Infrastructure`, `Web`, `Console`, `Tests`).
- **23.2** GitHub `Matza37/VIS_Projekt`.
- **23.3** **Odchylka:** testy místo in-memory repozitáře používají JSON úložiště v dočasné složce (a volitelně PostgreSQL); 13 testů.
- **23.4** Demo data pro všechny alternativy (kap. 7.25).
- **23.5** Demo scénář v README a v kap. 8.
- **23.6** `SimulatedClock`, nastavení v Diagnostice 1.
- **23.7** `.gitignore` vynechává bin/obj/data/logy/publish. Zip se dělá ručně (bez bin/obj).
- **23.8** Odevzdání 6. 12. 2026 23:59, prezentace 8. 12. 2026.

### 7.24 Dokumentace

- **24.1–24.2** Každý artefakt zvlášť jako PDF `VIS_AX.pdf`.
- **24.3** Verze 2 artefaktů podle finálního návrhu.
- **24.4** V A4 tři UC s celou sekvencí obrazovek (finálně všech 5).
- **24.5** Jednoduché UI, důraz na návrh a správnou implementaci.

### 7.25 Demo data, která aplikace vytvoří

- Uživatelé (heslo `Heslo123!`): `vlastnik`, `operator1`, `operator2`, `ridic1`, `ridic2`; zákazníci `novak@example.cz` (Ostrava), `svoboda@example.cz` (Opava), neregistrovaný Karel Dvořák (Havířov, `dvorak@example.cz`).
- Suroviny: Smrk 3 000 kg (min 2 000), Buk 1 500 (min 1 500), Dub 700 (min 1 500, z toho 400 rezervováno → pod minimem).
- Dodavatelé: Lesy Beskydy (smrk, buk; 25 km; 1 den), Pila Odry (dub; 40 km; 2 dny).
- 6 produktů podle R14, 3 stroje podle R15.
- Rozpracováno: OBJ-…-0001 (Novák, 120 balení briket smrk/dub = 1 200 kg) `VeVyrobe`, úkol PR-…-001 1 000 kg `Probiha` na briketovacím lisu (operator1, rezervováno smrk 600 + dub 400); PR-…-002 polínka dub 900 kg `VeFronte`; dnešní trasa ridic2 se 3 rozvozy (13:00, 14:10, 15:20); potvrzený požadavek na dub u Pily Odry s vyzvednutím v 7:50 pro ridic1.

---

## 8. Odpovědi na otázky z návrhu – kolo 2

Čísla odpovídají souboru `otazky_kolo2.md`.

### 8.1 Část A – dotazy

- **14.4 Jak web bez Razor Pages?** Varianta B: ASP.NET Core **Minimal API** (`ApiEndpoints.cs`) + statické HTML/JS ve `wwwroot`. Endpointy jen volají fasády BL a vracejí DTO jako JSON; HTML stránky volají API přes `fetch` (`app.js`). Žádný MVC ani Razor, prezentační vrstva je čistě oddělená.
- **14.5 Nepožaduje zadání API?** Ne. API vzniklo jen proto, že ho web potřebuje. Konzole API nepoužívá, referencuje BL + DAL přímo a pracuje se stejným úložištěm → propojení web ↔ konzole přes sdílenou BL a data.
- **14.7 Docker na školním PC?** Docker Desktop potřebuje admin práva. Rozhodnutí: prezentovat z notebooku s Dockerem; když to nepůjde, celé demo běží na JSON (`--storage json`), které nic nepotřebuje. `publish.ps1` vyrobí self-contained `.exe` bez nutnosti instalovat .NET.

### 8.2 Část B – upřesnění

- **R1** Audit je implementovaný (`AuditObserver` → `audit_logs`), uchování se neomezuje.
- **R2** Web: registrace, přihlášení, katalog, košík, UC-01 se všemi alternativami, Moje objednávky (seznam + detail se zprávami), profil (UC-03).
- **R3** A4: celé sekvence obrazovek pro všech 5 UC + přihlášení.
- **R4** Varianta B (Minimal API + HTML/JS).
- **R5** Konzole přímo BL + DAL.
- **R6** Demo: Docker + self-contained build + JSON jako záloha.

### 8.3 Část C – úložiště

- **R7** Ano. Web i konzole míří do stejné složky `data/json` (kořen se hledá podle `Drevovyroba.slnx`); `JsonUnitOfWork` drží po dobu operace zámek `.lock` (`FileShare.None`, až 50 pokusů po 100 ms) a každá UoW čte soubory znovu, takže vidí změny druhého procesu.
- **R8** `"Storage": "Sql" | "Json"` v `appsettings.json`, přepsatelné `--storage json`; hlavička konzole ukazuje aktivní úložiště; za běhu se úložiště nepřepíná.
- **R9** Export mezi úložišti není; obě se naplní stejným `DemoDataSeeder`.
- **R10** Aktor Čas: `TimeActorService` (BackgroundService ve webu, každých `TimeActorIntervalMinutes` = 60 min) + ruční spuštění Vlastník → 7. Na obhajobě použít ruční.

### 8.4 Část D – seznam UC

- **R11** 01–21 beze změny, 22 Příjezd a naskladnění, 23 Obnovení stroje, 24 Notifikace, 25 Správa dodavatelů, 26 Registrace, 27 Přihlášení, 28 Katalog a košík (celkem 28).
- **R12** Ano, neregistrovaný zákazník = `Customer` s `user_accounts` řádkem bez loginu a hesla (CTI vyžaduje řádek předka). Při registraci stejným e-mailem se mu účet doplní (`AuthService.RegisterCustomer`; test `Registration_upgrades_unregistered_customer`).
- **R13** Zákazník na webu nerušit; ruší vlastník v konzoli (menu 3 → Z), uvolní rezervace a zruší úkoly ve frontě.

### 8.5 Část E – demo data

- **R14** Produkty: Polínka dub 33 cm (1 prms = 450 kg, 2 300 Kč, 100 % dub), Polínka buk 33 cm (450 kg, 2 200 Kč), Polínka smrk 33 cm (400 kg, 1 600 Kč), Brikety smrk/dub (balení 10 kg, 75 Kč, 60/40), Brikety buk (10 kg, 85 Kč), Pelety smrk (pytel 15 kg, 110 Kč). Výtěžnost 1:1.
- **R15** Štípačka 800 kg/h, Briketovací lis 300 kg/h, Peletovací linka 400 kg/h.
- **R16** Účty viz kap. 7.25, heslo `Heslo123!`.
- **R17** Lesy Beskydy (smrk, buk; 25 km; 1 den), Pila Odry (dub; 40 km; 2 dny).

### 8.6 Část F – výpočty

- **R18** Stub podle města (Ostrava 12, Frýdek-Místek 25, Havířov 20, Karviná 30, Opava 45, Nový Jičín 40, jinak 30 km); Gateway: `FakeMapApi` vrací JSON `{distance_m, duration_s}` podle PSČ, `DistanceMapper` převede na `DistanceQuote`.
- **R19** Generování plánu (`GeneratePlan`): objednávky `Prijato`/`PripravenoKZavozu` s termínem ≤ den plánu, které ještě nejsou v plánu, + potvrzené požadavky na suroviny; seřadí podle km a rozdělí střídavě mezi řidiče do 10 t na vůz; časy start 7:00, jízda podle rozdílu km při 50 km/h (min. 10 min), 30 min na zastávku.
- **R20** Ano, jedna trasa míchá rozvoz i vyzvednutí (rozliší je dědičnost).
- **R21** Zákazník vidí jen datum.
- **R22** Ohrožená objednávka: stav + „Termín se upřesňuje“, v detailu zprávy z `communication_logs`.

### 8.7 Část G – konzole

- **R23** Hlavička: název, uživatel a role, úložiště, režim ext. služeb, simulovaný čas, zvolený stroj.
- **R24** Diagnostika: čas, STUB/GATEWAY, posledních 20 SQL příkazů s parametry, Identity Map + Lazy Load, audit s filtrem, technický log, odeslané zprávy, historie příkazů, mapa vzorů, reset dat. UC-20/21 ručně v menu 7.
- **R25** Žlutý blok „Změny v úložišti“ po každé akci (např. `orders #5: status Prijato → NaCeste`).

### 8.8 Část H – postup a odevzdání

- **R26** Návrh dokončen 28. 11., implementace hotová.
- **R27** Markdown + PlantUML → PDF.
- **R28** VIS_A7.pdf: návod ke spuštění, demo scénář, tabulka vzor → soubor, seznam změn; zip s kódem bez bin/obj.
- **R29** Kód v `src/`, testy v `tests/`, dokumentace v `docs/`.
- **R30** Tabulka velikostí přepočtena ve finálním návrhu.
- **R31** Finální návrh = `navrh_IS_final.md`.

---

## 9. Odchylky implementace od finálního návrhu

| Návrh | Implementace | Proč |
|---|---|---|
| `timestamptz` | `timestamp` (lokální čas) | aplikace pracuje v místním čase a se simulovaným časem; jednodušší a čitelnější výpisy |
| `seed.sql` + seed JSON | C# `DemoDataSeeder` | jeden zdroj pro obě úložiště, data relativně k dnešku (trasa „dnes“ funguje kdykoli) |
| Dub 300 kg | Dub 700 kg, z toho 400 rezervováno | rezervace pro běžící PR-001 (smrk 600 + dub 400) musí být krytá; volně 300 kg zůstává |
| PR-002 obecně | PR-002 = polínka dub 900 kg | aby fronta štípačky obsahovala úkol a dub byl pod tlakem |
| OBJ-0001 10 balení | 120 balení (1 200 kg) | aby PR-001 (1 000 kg) dával smysl jako doplnění |
| Bootstrap CSS | vlastní CSS | méně závislostí, styl A4 |
| úkol vyzvednutí při potvrzení UC-08 | vznikne při generování plánu UC-09 | řidič a den se určují až při plánování |
| testy s in-memory repozitářem | testy nad JSON v dočasné složce (+ volitelně PostgreSQL) | testují se skutečné mappery a UoW |
| `Lazy<T>` | `Func<T>` + cache v entitě | doména nezávisí na DAL, stejné chování |
| UC-20 denně v 6:00, UC-21 hodinově | obě hodinově + ručně | jednodušší, demo stejně ručně |
| port neuveden | web na 5080 / 5081 | |
| notifikace pro konkrétního vlastníka | `recipient_id = NULL` = všem vlastníkům | ve firmě je jeden vlastník |
| vlastník „přístup k menu řidiče“ | volba R | |
| F5 / F8 | navíc klávesy D / P | VS Code terminál zachytává F5 |
| ruční úprava plánu jízd, ruční km | neimplementováno | mimo 5 hlavních UC |
| UC-13 při nedostatku vytvoří požadavek | jen odmítne s hláškou | požadavek vzniká v UC-01 nebo UC-20 |
| fronta podle termínu objednávky | probíhající → priorita → datum vzniku | jednodušší, předvídatelné |
| Docker volitelný / portable PostgreSQL | Docker Compose + JSON záloha | rozhodnutí z kola 2 |

---

## 10. Pravděpodobné otázky na obhajobě a odpovědi

**Proč Data Mapper a ne Active Record / Table Data Gateway?**
Potřebujeme dvě úložiště nad stejnou doménou. S Data Mapperem doménové objekty o úložišti nic nevědí; stačí napsat druhou sadu mapperů (JSON) a BL se nemění. Active Record by SQL zabudoval do entit.

**Kde je Unit of Work a co přesně dělá?**
`SqlUnitOfWork` / `JsonUnitOfWork`. Každá operace fasády ji otevře v `ApplicationService.Run`. Načtené objekty si pamatuje se snímkem hodnot, nové registruje `Add()`. `Commit()` udělá INSERT nových, UPDATE jen změněných sloupců a DELETE, vše v jedné transakci; seznam změn vidíte ve žlutém bloku konzole.

**Jak funguje Identity Map? Ukažte.**
Slovník `(typ, id) → objekt` v Unit of Work. Mapper se při `GetById` nejdřív podívá do mapy. Diagnostika 4: dvakrát `GetById(1)` ve stejné UoW → stejná instance, v nové UoW → jiná instance.

**Kde je Lazy Load?**
`Order.Customer` a `Product.Recipe`. Mapper předá entitě delegát (`Func`), který se zavolá až při prvním přístupu. Diagnostika 4 ukazuje „receptura načtena před přístupem = False, po přístupu = True“.

**Jak se přepíná úložiště?**
`appsettings.json` `Storage` nebo `--storage json`. `RepositoryFactory` vytvoří `SqlDataStoreFactory` nebo `JsonDataStoreFactory` (Abstract Factory); zbytek aplikace pracuje jen s `IDataStoreFactory` a `IUnitOfWork`.

**Kde je dědičnost a jak je namapovaná?**
Úkoly jízdy (`RouteTask` → `DeliveryTask`, `PickupTask`) = Single Table Inheritance s diskriminátorem `task_type`; uživatelé (`UserAccount` → `Customer`, `Employee`) = Class Table Inheritance (3 tabulky, sdílené `id`). Mappery kopírují hierarchii (Inheritance Mappers, Template Method).

**Co se stane, když dva zákazníci objednají poslední zboží současně?**
Kalkulace nic nerezervuje. Při potvrzení `PlaceOrder` načte produkty přes `SELECT … FOR UPDATE` (druhá transakce čeká), znovu zkontroluje sklad a pokud vyjde horší scénář nebo pozdější termín než v kalkulaci, objednávku odmítne a zákazník udělá novou kalkulaci. V JSON režimu chrání souborový zámek.

**Jak je řešená bezpečnost?**
Hesla SHA-256 se solí (16 B), porovnání v konstantním čase. Autorizace v BL v každé metodě fasády (`AuthorizationService.Require`), ne jen skrytím menu. Zákazník nevidí cizí objednávku (403). Cookie `HttpOnly`, `SameSite=Strict`, antiforgery token v hlavičce. SQL jen parametrizované. Chyby: uživatel dostane bezpečnou hlášku, detail jde do technického logu.

**Proč Observer? Co by bylo bez něj?**
Služba by musela sama psát audit, notifikace a SMS u každé operace. Takto jen vyhlásí událost (`MachineBreakdownEvent`) a pozorovatelé se postarají; přidat nový kanál = nový pozorovatel. Audit a notifikace se zapíší ve stejné transakci, SMS se odešle až po úspěšném commitu.

**Kde je Strategy a proč?**
Tři větve UC-01 (vše skladem / nutná výroba / chybí surovina) = tři třídy `IDeliveryEstimateStrategy`; `DeliveryEstimator` vybere podle výsledku kontroly skladu. Další strategie: cena dopravy a sleva (`NoDiscount` jako Special Case).

**Kde je Factory Method?**
`RouteTaskCreator.CreateTask()` je abstraktní, `DeliveryTaskCreator` vytvoří `DeliveryTask`, `PickupTaskCreator` vytvoří `PickupTask`. `GeneratePlan` pracuje jen se seznamem tvůrců, nezná konkrétní typy.

**Kde je Command?**
Akce konzole: `FinishProductionCommand` (F5), `ReportFaultCommand` (F8), `ConfirmLoadingCommand`, `ReportDelayCommand`… `CommandExecutor` je spustí, vypíše výsledek, uloží do historie (Diagnostika 8) a do auditu.

**Singleton – proč a kde?**
`AppConfig` (jedna konfigurace), `DbConnectionFactory` (jeden connection string), `DocumentNumberGenerator` (jedno číslování dokladů; poslední číslo je v tabulce `sequences`, aby přežilo restart a fungovalo z webu i konzole současně).

**Rozdíl Service Layer a Facade?**
Aplikační služby jsou obojí: Service Layer (EAA) = hranice BL s transakcí a autorizací; Facade (GoF) = jednoduché rozhraní nad složitým podsystémem doménových tříd.

**Proč konzole nevolá API?**
Zadání API nevyžaduje; konzole sdílí BL a DAL jako knihovny. Architektura by to umožnila (tenký klient), ale bylo by to víc práce bez přínosu pro zadání.

**Jak se do JSON zapisuje, aby se data nepoškodila?**
Zápis do `*.tmp` a přejmenování (atomické na úrovni souboru), zámek `.lock` proti souběhu web/konzole, zápis jen při `Commit()`.

**Kde se kontroluje, že objednávka nemůže přeskočit stav?**
V entitě: `Order.ChangeStatus` → `EnsureTransition` vyhodí `DomainException`, pokud aktuální stav není v povolených. Test `Order_rejects_invalid_transition`.

**Jak se počítá termín dodání?** Kap. 6 (tabulka) – vše skladem D+1; výroba = hodiny/8 + fronta + 1; surovina = + dodací lhůta + 1. Pracovní dny Po–Pá.

**Co je „aktor Čas“?**
`TimeActorService` ve webu spouští každou hodinu UC-20 (kontrola minim) a UC-21 (přepočet termínů) jako uživatel `CurrentUser.System`; vlastník je může spustit ručně (menu 7).

**Kde jsou data a jak ověřím stav po UC?**
Kap. 2.3 a `navod.txt`: SQL v Dockeru (`docker exec -it drevovyroba-db psql -U drevovyroba`), JSON v `data/json`. Konzole vypíše změny; Diagnostika 3 ukáže SQL příkazy.

---

## 11. Doporučený průchod na obhajobě

1. `docker compose -f db/docker-compose.yml up -d`, web a konzole; hlavička konzole (SQL, STUB, čas).
2. **UC-01 hlavní:** web, `novak@example.cz`, 2 prms polínek buk → D+1 → potvrdit; v konzoli vlastníka objednávka a notifikace; `SELECT` z `orders`.
3. **UC-01 alt. B:** 200 pytlů pelet (3 000 kg) → nutná výroba, úkol ve frontě peletovací linky.
4. **UC-01 alt. A:** polínka dub → chybí dub → dlouhý termín, návrh požadavku + notifikace.
5. **UC-14:** `operator1`, briketovací lis, F5, 1 000 kg (hlavní) nebo 800 kg (alt. → nový úkol s vysokou prioritou).
6. **UC-15:** F8 fatální porucha (notifikace, objednávka ohrožená, na webu „Termín se upřesňuje“) / zásek 15 min; UC-23 obnovení.
7. **UC-17:** vlastník vygeneruje plán (menu 5 → G), `ridic1` zahájí trasu, naloží plné / menší množství dubu → varování + nový návrh; UC-22 příjezd → naskladnění.
8. **UC-19:** `ridic2` zahájí trasu, zpoždění 20 min (zprávy zákazníkům) / 60 min (přesun na další den).
9. Přepnout na JSON (`--storage json`), zopakovat jeden UC, ukázat soubory v `data/json`.
10. Diagnostika: STUB ↔ GATEWAY, Identity Map, SQL, audit, log, mapa vzorů; bezpečnost: cizí objednávka → 403, zaměstnanec se na web nepřihlásí.
