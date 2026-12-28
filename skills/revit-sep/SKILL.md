---
name: revit-sep
version: 1.0.0
description: >-
  SEP (Skill-Execution Protocol) for Autodesk Revit (2021 / 2023 / 2024 / 2025) — прямое
  управление запущенным Revit через локальный CLI-клиент `sep.exe` (Windows Named Pipes +
  ExternalEvent + встроенный Roslyn C#-раннер + SDK `Sep.*`), полностью без MCP.
  Использовать при любых задачах чтения, моделирования, аудита, оформления или работы
  с семействами/документами в Autodesk Revit.
---

# SEP (Skill-Execution Protocol) for Autodesk Revit

Прямой кодовый мост к запущенному Autodesk Revit (**2021 / 2023 / 2024 / 2025**) через локальный CLI `sep.exe` — **полностью без MCP**, работает с любой ИИ-моделью и любым агентом (Antigravity, Claude Code, Codex, Cursor, Gemini CLI, Windsurf и др.).

- **CLI:** `sep` (полный путь: `%LocalAppData%\RevitSEP\app\sep.exe` или `%LocalAppData%\RevitSEP\cli\sep.exe`, добавлен в пользовательский `PATH`). Если в уже открытой сессии терминала голый `sep` не находится, вызывай напрямую `& "$env:LOCALAPPDATA\RevitSEP\app\sep.exe" ...`.
- **Первичное подключение (любая модель):** команда `sep connect` за один вызов возвращает список живых Revit, открытые диалоги, активные скиллы пользователя и текст данного скилла.
- **Песочница Windows:** если агент запускает команды терминала в песочнице, выполняй `sep ...` с доступом к локальным Windows Named Pipes (в Antigravity — `BypassSandbox: true`).
- **Живой монитор в Revit:** всегда передавай человекопонятный `--summary "..."` (3–8 слов по-русски) в `sep exec` и пиши краткие итоги через `Sep.Log(...)` — они отображаются карточками в пристыкованной панели **«SEP — Монитор ИИ»** внутри Revit.
- **Справочники скилла:**
  - [references/architecture-and-sdk.md](references/architecture-and-sdk.md) — архитектура SEP v1.0, сигнатуры и примеры всех методов SDK `Sep.*`, шаблон `IFailuresPreprocessor`.
  - [references/troubleshooting-and-gotchas.md](references/troubleshooting-and-gotchas.md) — типовые грабли (PowerShell-кавычки, `Doc.Regenerate()` перед вставкой окон/дверей, отличия API 2021–2024 vs 2025, таблица русских шаблонов `.rte`, цифровая подпись DLL и диагностика `Busy`).

---

## Команды CLI (`sep`)

### 1. Подключение, инстансы, запуск и умное ожидание Revit
```powershell
sep connect
sep instances
sep dialogs
sep launch 2025 --timeout 600
sep launch 2023,2024,2025 --keep-alive --timeout 600
sep wait 2023,2024,2025 --timeout 600
sep setup-agent
```
- `sep connect` — единый handshake: возвращает живые Revit, открытые диалоги, включённые пользователем скиллы (`config.json`) и протокол `revit-sep`.
- `sep instances` — JSON живых копий Revit, подключённых к SEP (`processId`, `revitVersion`, `revitBuild`, `pipeName`, `activeDocumentTitle`, `uiState`).
- `sep dialogs` — снимок всех запущенных `Revit.exe` + статус подключения SEP + открытые модальные окна (`blockingDialogs`, с фильтрацией заставки `SECSplashWnd` и фоновых `*Monitor`).
- `sep launch <годы>` / `sep wait <годы>` — принимает 1 версию (`2023`) или список через запятую (`2023,2024,2025`), отслеживает последовательные окна подтверждения («окна подряд») в `stderr` (`[LAUNCHED]`, `[DIALOG]`, `[DIALOG_CLOSED]`, `[READY]`) и завершается кодом `0` с JSON сразу при выходе всех версий в `Ready`.
- `sep setup-agent` — раскладывает выбранные в трее (или `config.json`) скиллы во все найденные ИИ-агенты на ПК (`.agents`, Antigravity, Claude Code, Codex, Cursor, Gemini CLI, Windsurf).

**Обязательный протокол запуска Revit (чтобы окна не закрывались и агент не «залипал»):**
1. Для запуска 1 или нескольких версий Revit, которые должны остаться открытыми на экране пользователя, запусти **одну** daemon-команду (`IsDaemon: true`, `BypassSandbox: true`):
   `& "$env:LOCALAPPDATA\RevitSEP\cli\sep.exe" launch 2023,2024,2025 --keep-alive --timeout 600`
   и **сразу параллельно** — обычную задачу ожидания (`IsDaemon: false`, `NotificationTimeoutSeconds: 25`):
   `& "$env:LOCALAPPDATA\RevitSEP\cli\sep.exe" wait 2023,2024,2025 --timeout 600`.
2. Если через 25 секунд пришло уведомление и в логе видны строки `[DIALOG]` (или подтверждены через `sep dialogs`), сообщи пользователю **точные заголовки окон и версии Revit** и обязательно укажи, что **писать «готово» не нужно — `sep wait` продолжает ждать в фоне**.
3. **НЕ останавливай и НЕ убивай** фоновый `sep wait`: как только пользователь закроет последнее окно в цепочке («окна подряд») и все Revit выйдут в `Ready`, `sep wait` завершится кодом `0` и мгновенно разбудит агента для продолжения работы.
4. Никогда не нажимай окна безопасности/подтверждения программно. Чтобы сам плагин SEP не вызывал «Безопасность — Надстройка без подписи» после пересборок, один раз выполни `setup_sep_cert.ps1` и собирай через `build_and_deploy.ps1 -Deploy` (автоподпись SHA-256).

### 2. Управление документами (работает даже на экране «Главная»)
```powershell
sep docs list [--pid <PID>] [--version <Year>]
sep docs open --path "C:\path\to\model.rvt" [--pid <PID>] [--no-activate]
sep docs new_project [--template "C:\ProgramData\Autodesk\RVT 2025\Templates\Russian\DefaultRUSRUS.rte"] [--path "C:\out.rvt"] [--pid <PID>]
sep docs new_family [--template "...rft"] [--path "C:\out.rfa"] [--pid <PID>]
sep docs save [--title "..."] [--pid <PID>]
sep docs save_as --path "C:\path\out.rvt" [--title "..."] [--pid <PID>]
sep docs close [--title "..."] [--save] [--pid <PID>]
```
- При нескольких открытых Revit **всегда указывай `--pid <PID>`** (или `--version <Year>`), команды можно выполнять **параллельно** сразу в нескольких версиях.
- Полный список путей русских шаблонов `.rte` (Архитектура, Строительство, КР, Системы, ОВ, ВК, ЭОМ) — см. [references/troubleshooting-and-gotchas.md](references/troubleshooting-and-gotchas.md).

### 3. Живая справка по Revit API (рефлексия по загруженной `RevitAPI.dll`)
```powershell
sep api "Floor.Create" [--pid <PID>] [--max 30]
sep api "FamilyItemFactory.NewBlend" [--pid <PID>]
sep api "BuiltInParameter.EXTRUSION" [--pid <PID>]
```
Работает за ~20 мс прямо в памяти текущей версии Revit (`2021 / 2023 / 2024 / 2025`), даже без открытого документа.

### 4. Выполнение C# в Revit через Roslyn (`sep exec`)
- **Основной способ (рекомендуется всегда, если есть кавычки, `$"..."` или больше 1 строки):** сохранить C#-скрипт в `$env:TEMP\task.cs` (UTF-8) и передать `--file`:
  ```powershell
  sep exec --file "$env:TEMP\task.cs" --summary "Краткое описание действия" [--pid <PID>] [--dry-run] [--doc "ИмяДокумента"] [--timeout 120]
  ```
- **Однострочник `--code`:** использовать только для простых выражений **без вложенных кавычек и `$""`** (в PowerShell 5.1 кавычки внутри `--code` при передаче в `.exe` обрезаются!):
  ```powershell
  sep exec --code "return Doc.Title;" --summary "Проверка активного документа" --pid <PID>
  ```
- **`--dry-run`:** автоматически оборачивает выполнение в `TransactionGroup` и откатывает все изменения (`RollBack`), возвращая `returnValue`, `logs` и `failures`. Используй для безопасного зонда и проверки сложных операций.

### 5. Индекс и чтение локальных скиллов
```powershell
sep skills list
sep skills read revit-ios-families [references/revit-api-recipes.md]
```

---

## Глобальные переменные и встроенный SDK `Sep.*` внутри C#-скриптов

Не пиши верхнеуровневые `using` и `class` — базовые пространства имён (`System`, `System.IO`, `System.Linq`, `System.Text`, `System.Text.RegularExpressions`, `System.Collections.Generic`, `Autodesk.Revit.DB`, `Plumbing`, `Mechanical`, `Electrical`, `Architecture`, `Structure`, `Lighting`, `Autodesk.Revit.UI`, `Newtonsoft.Json`) уже подключены.

Доступные глобальные объекты:
- **`Doc`** (`Document`), **`UiDoc`** (`UIDocument`), **`UiApp`** (`UIApplication`), **`App`** (`Application`).
- **`Sep`** (`SepHelpers`):
  - `Sep.MM(double mm)` / `Sep.ToMM(double ft)` — перевод мм ↔ футы.
  - `Sep.Log(string msg)` — краткая строка итога (попадает и в JSON-ответ, и в карточку **SEP Панели**).
  - `Sep.GetLinks(string nameContains = null)` — загруженные `RevitLinkInstance`.
  - `Sep.RayCastLinks(XYZ p0, XYZ p1, string linkFilter = null, params BuiltInCategory[] cats)` — точный `Solid`-лучевой промер элементов связей с учётом `GetTotalTransform()`.
  - `Sep.Capture3DPreview(string outPrefix, BoundingBoxXYZ sectionBox, XYZ eye, XYZ target, int pixelSize = 1200, DisplayStyle style = DisplayStyle.ShadingWithEdges)` — экспорт чистого 3D PNG в откатываемой транзакции (не засоряет виды модели).
  - `Sep.ParseDwg(string dwgPath)` — парсинг AutoCAD DWG в памяти через `ACadSharp` без импорта в Revit.
  - `Sep.InspectApi(string query, int maxResults = 25)` — рефлексия по `RevitAPI.dll`.

---

## Обязательные правила работы с SEP
1. Сначала проверь `sep instances`; если нужная версия не запущена — запускай по протоколу `sep launch --keep-alive` + `sep wait` (никогда не зависай без фонового `sep wait`).
2. Если `uiState == "Busy"` или команда зависла по таймауту — сразу вызови `sep dialogs`, чтобы увидеть открытое модальное окно в Revit.
3. При сомнениях в сигнатуре API между Revit `2021 / 2023 / 2024 / 2025` (особенно `ElementId.IntegerValue` vs `.Value`, `Floor.Create`, `UnitTypeId`) — сначала вызови `sep api "Type.Member"`.
4. При создании/дублировании `FamilySymbol` (двери, окна, фитинги) **обязательно вызывай `Doc.Regenerate()` ДО `NewFamilyInstance(...)`**, иначе проёмы не вырежутся в стене.
5. Всегда проверяй `TransactionStatus` и массив `failures` в JSON-ответе; при сложных изменениях сначала прогоняй `--dry-run`.
6. Для визуального контроля геометрии вызывай `Sep.Capture3DPreview(...)` и проверяй полученный PNG через `read_file`.
7. Не сохраняй и не синхронизируй рабочие файлы пользователя без явной просьбы.
