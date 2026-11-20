# Общее ревью блока E — 20 ноября 2026

Статус: DONE — все малые сценарии E01–E07 приняты в согласованных границах и с явно разрешённым временным балансом. Общее ревью завершено; разрешена локальная фиксация, без push.
Базовый HEAD: `2e7969a6f3970360af9e3ca6c5f26a150326e704` (`main`).

## Результат

Поместье после заселения; настоящие очереди строительства, производства осколков и лечения; непрерывные мастерские платины и духа; сбор в ограниченное хранилище; ускорители; работающие гильдии с членством/ролями/передачей лидерства; очковые взносы и бонусы к новым стройкам/выработке ресурсов. JWT-владелец, атомарные кошельки/результаты/квитанции, повтор запроса без повторного эффекта.

Пакет U утверждён владельцем 20.11.2026. После запроса полного E владелец отдельно разрешил заглушки и самостоятельный выбор отсутствующих значений. Реальные значения с ячейками и SHA книг отделены от временной формулы лечения/гильдейских лимитов/валюты неподписанных строительных цен. Подробности: STAGE5-E-RUNTIME.md (память: planning/E-RUNTIME-20261120.md). Полный E здесь означает все малые карточки, не все будущие комнаты/ветки/эффекты всей игры.

## Найденные и исправленные проблемы

- Выдача больше не сбрасывает накопленные ресурсы; балансы сохраняются, выдача однократная. Существующий отряд переиспользуется. До заселения выдача запрещена.
- После готовности стройки уровень уже действует, очередь остаётся занятой до получения. Состояние долговечно и восстанавливается по времени сервера.
- Переполнение не уничтожает целый избыток и не начисляет пропущенное время остановки. Дробь отбрасывается только при сборе.
- Лечащийся герой удаляется из отряда, недоступен для повторного назначения/боя до получения, включая уже готовое незабранное лечение. Лечится и HP=0; при росте уровня восстанавливается актуальный максимум.
- Общий порог исследования сериализован блокировкой гильдии. Два последних взноса не дают двойного уровня; после пятого уровня лишний участник не теряет деньги. Повтор одной команды списывает ровно один раз; изменение валюты с тем же ID отвергается.
- Передача лидерства сохраняет единственного лидера в одной транзакции. Права и членство проверяются на сервере.
- Импорт целочисленных полей XLSX исправлен: числовое 2000.0 записывается в JSON как целое 2000.

## Проверки

Рабочее дерево: `dotnet test AncientServer.sln --no-restore -m:1 /nodeReuse:false` с явной тестовой строкой подключения: **591 passed, 0 failed, 0 skipped**, 46 секунд.
TRX: `/Users/yarul/Documents/Codex/2026-10-29/referenced-chatgpt-conversation-this-is-an/outputs/review-tests/e-full-review.trx`.
Целевой прогон экономики/гильдии/выдачи: 27/27, 0 skipped до последних дополнительных регрессий, включённых в общий прогон.
Первоначальный домен исследований: 9/9. Повторный импорт исходных книг совпал с runtime JSON побайтно. `git -c core.whitespace=cr-at-eol diff --cached --check` проходит.
Отдельная копия именно staged-кода без сторонних изменений и секретных конфигураций: **591 passed, 0 failed, 0 skipped**, 47 секунд. Зависимости восстановлены только из локального NuGet-кэша. TRX: `/Users/yarul/Documents/Codex/2026-10-29/referenced-chatgpt-conversation-this-is-an/outputs/review-tests/e-staged-final.trx`. После прогона сверено совпадение staged-исходников/контента с проверенной копией; последующие изменения только в отчётных Markdown-файлах.

## Миграции и границы

Добавлены AddEstatesAndRooms, AddEstateProvisioning, AddEstateEconomyAndGuildResearch. Только маркированная тестовая БД 55432; рабочая 5432 не менялась, приложение не развёртывалось. Заселение и выдача — две короткие транзакции; после сбоя выдача восстанавливается отдельным API.
Ограничения текущего объёма: 9 однозначных типов комнат; обычные осколки тира 1; корень добычи и первые три потомка исследований. Реально подключены бонусы стройки и выработки платины/духа. Бонус походной добычи хранится, но будущая походная механика пока не реализована. Остальные ветки, вера, мифические/божественные рецепты, эффекты кузни/гарнизона, гильдейские войны/территории/чат/помощь, C07 и Unity не входят в эти малые карточки. Временный баланс явно доступен в каталоге и снимках операций; это не данные команды.
Автоматический Cline-пилот остановился на `permission_scope_denied`, без переноса его изменений. Реализация и ревью этого завершения выполнены Codex; исправление всей автоматизации не заявляется.
Сторонние AuthController/ProfileController/WorldGenerator/chenado/AccountController/SupportController/DTO/.clinerules не включены в коммит и не откатывались. Push запрещён до дальнейшего решения владельца.

## Состав подготовленного коммита

- `.gitignore`
- `AncientServer.Tests/BuildingCatalogTests.cs`
- `AncientServer.Tests/BuildingMaterials.cs`
- `AncientServer.Tests/EstateContentTests.cs`
- `AncientServer.Tests/EstateEconomyTests.cs`
- `AncientServer.Tests/EstateGuildTests.cs`
- `AncientServer.Tests/EstateMigrationTests.cs`
- `AncientServer.Tests/EstateModelTests.cs`
- `AncientServer.Tests/EstateProvisioningApiTests.cs`
- `AncientServer.Tests/EstateProvisioningMigrationTests.cs`
- `AncientServer.Tests/EstateProvisioningTests.cs`
- `AncientServer.Tests/GuildResearchDomainTests.cs`
- `AncientServer.Tests/PlayerHeroMigrationTests.cs`
- `AncientServer.Tests/PostgresFixture.cs`
- `Content/buildings-catalog.v1.json`
- `Content/estate-content.v1.json`
- `Content/estate-provisional.v1.json`
- `Controllers/CombatController.cs`
- `Controllers/EstateController.cs`
- `Controllers/EstateOperationsController.cs`
- `Controllers/GameController.cs`
- `Controllers/SquadsController.cs`
- `Data/AncientGameContext.cs`
- `Migrations/20261117072036_AddEstatesAndRooms.Designer.cs`
- `Migrations/20261117072036_AddEstatesAndRooms.cs`
- `Migrations/20261120094138_AddEstateProvisioning.Designer.cs`
- `Migrations/20261120094138_AddEstateProvisioning.cs`
- `Migrations/20261120103834_AddEstateEconomyAndGuildResearch.Designer.cs`
- `Migrations/20261120103834_AddEstateEconomyAndGuildResearch.cs`
- `Migrations/AncientGameContextModelSnapshot.cs`
- `Models/BuildingCatalog.cs`
- `Models/CommandReceipt.cs`
- `Models/Estate.cs`
- `Models/EstateBuildSlot.cs`
- `Models/EstateOperations.cs`
- `Models/Player.cs`
- `Models/Room.cs`
- `Services/BuildingCatalog.cs`
- `Services/BuildingCatalogValidator.cs`
- `Services/BuildingReachability.cs`
- `Services/Combat/BattleSession.cs`
- `Services/EstateCommands.cs`
- `Services/EstateContent.cs`
- `Services/EstateGuildCommands.cs`
- `Services/EstateLifecycle.cs`
- `Services/EstateOwnership.cs`
- `Services/EstateProvisioning.cs`
- `Services/GuildResearchDomain.cs`
- `Services/SquadRoster.cs`
- `docs/SERVER-TIME-AND-COMMANDS.md`
- `docs/STAGE5-CLINE-PLAN.md`
- `docs/STAGE5-E-RUNTIME.md`
- `docs/STAGE5-OWNER-DECISIONS-20261106.md`
- `docs/STAGE5-QUESTIONS.md`
- `tools/import_estate_content.py`
- `tools/xlsx_cells.py`
