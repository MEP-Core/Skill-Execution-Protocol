<p align="center">
  <img src="docs/assets/sep_logo.jpg" alt="SEP Logo" width="120" style="border-radius: 20px;" />
</p>

<h1 align="center">SEP — Skill-Execution Protocol for Autodesk Revit</h1>

<p align="center">
  <strong>Прямое управление Autodesk Revit (2021 / 2022 / 2023 / 2024 / 2025) из любой ИИ-модели через локальный CLI + Roslyn + модульные Markdown-скиллы — без тяжёлого MCP.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Revit-2021%20%7C%202022%20%7C%202023%20%7C%202024%20%7C%202025-F28C28?style=flat-square" alt="Revit Versions" />
  <img src="https://img.shields.io/badge/.NET-4.8%20%2F%208.0-151C28?style=flat-square" alt=".NET" />
  <img src="https://img.shields.io/badge/Version-v2.0.0-22C55E?style=flat-square" alt="Version" />
  <img src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" alt="License" />
</p>

---

## Зачем нужен SEP?

Классические MCP-серверы для Revit загружают в контекст модели десятки однотипных JSON-схем, тратят токены на каждый запрос и всё равно упираются в нехватку конкретных методов API.

**Skill-Execution Protocol (SEP)** меняет подход:
- **Один прямой кодовый мост к Revit API** (`sep.exe` → Windows Named Pipe → `ExternalEvent` → встроенный компилятор **Roslyn C#**).
- **Модульные Markdown-скиллы (`SKILL.md`)** с проверенными BIM-стандартами, формулами и рецептами — модель читает только то, что реально нужно для текущей задачи.
- **Работает с любой моделью и любым агентом:** Antigravity, Claude Code, OpenAI Codex, Cursor, Gemini CLI, Windsurf, а для клиентов без терминала (например, Claude Desktop) встроен тонкий 5-туловый fallback `sep mcp`.
- **Самообучающееся подключение (`sep connect`):** достаточно сказать любой модели *«подключись к Revit через SEP»* — SEP сам отдаст ей протокол, список открытых версий Revit и включённые пользователем скиллы.

---

## Возможности и интерфейс

<table>
  <tr>
    <td align="center" width="33%">
      <strong>Трей: Скиллы и автообновление</strong><br/>
      <sub>Автоподхват всех скиллов на ПК, фильтры, импорт по URL GitHub и обновление на лету</sub><br/><br/>
      <img src="docs/assets/sep_tray_release.png" alt="SEP Tray Skills" width="260" />
    </td>
    <td align="center" width="33%">
      <strong>Трей: Revit и MCP</strong><br/>
      <sub>Вкл/выкл SEP в Revit (общий и по версиям) + единый мульти-конфигуратор любых MCP</sub><br/><br/>
      <img src="docs/assets/sep_tray_mcp.png" alt="SEP Tray Revit and MCP" width="260" />
    </td>
    <td align="center" width="33%">
      <strong>Панель в Revit (DockablePane)</strong><br/>
      <sub>Живой статус подключения и понятный журнал действий ИИ рядом со Свойствами</sub><br/><br/>
      <img src="docs/assets/sep_panel_preview.png" alt="SEP Dockable Panel in Revit" width="260" />
    </td>
  </tr>
</table>

### Что нового в v2.0.0
- **Включение и выключение интеграции SEP в Revit без прав админа:** главный тумблер + точечный выбор версий (`2021 / 2022 / 2023 / 2024 / 2025`), мгновенная пауза/возобновление канала в открытых окнах Revit и автоотключение скилла `revit-sep` (предметные скиллы при этом продолжают работать с выбранным MCP).
- **Единый мульти-MCP менеджер:** гибко включайте один, несколько MCP одновременно или ни одного — с автообнаружением локальных Revit MCP, универсальным XML-сканером любых сторонних `*MCP*.addin` в Revit, автоимпортом из всех ИИ-клиентов (включая **VS Code**) и добавлением новых MCP через JSON или выбор файла.
- **Универсальный автоподхват и автообновление всех скиллов:** панель подтягивает все локальные скиллы пользователя из всех ИИ-агентов (с безопасным сейфом), динамически обновляет каталог `skills_catalog.json` и проверяет/обновляет любые GitHub-скиллы на лету без закрытия Revit.
- **Поддержка Autodesk Revit 2022** (полный ряд **2021 / 2022 / 2023 / 2024 / 2025**).
- **Исправление кириллических путей Windows:** чистый UTF-8 без BOM в `.addin` и установка бинарников в `C:\ProgramData\RevitSEP\` — плагин стабильно стартует при любом имени пользователя Windows.
- **Встроенный SDK `Sep.*`, `--dry-run`, `sep launch/wait/dialogs` и цифровая подпись Authenticode.**

---

## Быстрый старт (Установка в 3 клика)

1. Скачай **`RevitSEP_Setup_v2.0.0.exe`** из раздела [**Releases**](../../releases/latest) (внутри уже встроен self-contained `.NET 8`, ничего дополнительно ставить не нужно).
2. Запусти установщик: он сам определит установленные на ПК версии Revit (`2021 / 2022 / 2023 / 2024 / 2025`), установит плагин, `sep.exe`, добавит `sep` в `PATH` и запустит иконку **SEP** в трее.
3. В окне трея отметь нужные скиллы и нажми **«ОК»** — SEP скачает свежие версии с GitHub и сам разложит их во все найденные ИИ-агенты (`.agents`, Antigravity, Claude Code, Codex, Cursor, Gemini CLI, Windsurf).

### Встроенные скиллы каталога v2.0.0
| Скилл | Назначение | Репозиторий |
|---|---|---|
| **`revit-sep`** *(Ядро)* | Протокол подключения, команды CLI, SDK `Sep.*`, обход типовых граблей Revit API | Встроен в SEP (`skills/revit-sep`) |
| **`revit-ios-families`** | Создание, параметризация и проверка инженерных семейств (RFA) ИОС (ОВ, ВК, ЭОМ, СС, светильники IES) | [MEP-Core/revit-ios-families](https://github.com/MEP-Core/revit-ios-families) |
| **`revit-ios-modeling`** | Моделирование и оформление инженерных сетей (RVT) по DWG/DXF, листы, Форма 3, спецификации ADSK | [MEP-Core/revit-ios-modeling](https://github.com/MEP-Core/revit-ios-modeling) |

---

## Архитектура

```text
Любая ИИ-модель / Агент (CLI или sep mcp)
   │  sep connect / sep exec / sep docs / sep api
   ▼
sep.exe  ──(Windows Named Pipe: RevitSEP-<Year>-<PID>, length-prefixed UTF-8 JSON)──►
   ▼
RevitSep.Addin (внутри процесса Revit.exe)
   ├─ SepPipeServer (фоновый поток: ping / api_lookup даже на экране «Главная»)
   ├─ ExternalEvent → Главный UI-поток Revit API
   ├─ SepRoslynEngine (Roslyn C# + SDK Sep.* + --dry-run + FailuresProcessing)
   └─ DockablePane «SEP — Монитор ИИ» (WPF)

RevitSep.Tray.exe (платформа в системном трее)
   ├─ Выбор скиллов → «ОК» → скачивание с GitHub + автораскладка по ИИ-агентам
   ├─ Общий конфиг %LocalAppData%\RevitSEP\config.json
   └─ Проверка обновлений при запуске (GitHub Releases API)
```

---

## Основные команды CLI (`sep`)

```powershell
# Самообучающееся подключение для любой модели (инстансы + протокол + активные скиллы)
sep connect

# Список живых копий Revit и проверка открытых модальных окон
sep instances
sep dialogs

# Запуск одной или нескольких версий Revit с мониторингом диалогов
sep launch 2023,2024,2025 --keep-alive --timeout 600
sep wait 2023,2024,2025 --timeout 600

# Управление документами (работает прямо с экрана «Главная»)
sep docs list --pid <PID>
sep docs new_project --pid <PID> --template "C:\ProgramData\Autodesk\RVT 2025\Templates\Russian\Construction-DefaultRUSRUS.rte"

# Живая рефлексия по загруженной RevitAPI.dll (~20 мс)
sep api "Floor.Create" --pid <PID>

# Выполнение C#-скрипта в Revit через Roslyn (с безопасным --dry-run)
sep exec --file script.cs --summary "Построение узла" --pid <PID> --dry-run

# Скачать активные скиллы с GitHub и разложить во все локальные ИИ-агенты
sep setup-agent

# Включить/выключить интеграцию SEP в Revit и управлять MCP из терминала
sep integration status
sep integration off --revit 2023
sep mcp-config list
```

---

## Структура репозитория и сборка из исходников

```text
Skill-Execution-Protocol/
├── RevitSep.Protocol/   # Общие контракты, Named Pipe транспорт, SepConfig и SepSkillManager
├── RevitSep.Addin/      # Плагин Revit 2021 / 2022 / 2023 / 2024 (.NET 4.8) и 2025 (.NET 8) + DockablePane
├── SepCli/              # CLI-клиент sep.exe + монитор диалогов + опциональный 5-туловый sep mcp
├── RevitSep.Tray/       # Платформа в системном трее (WPF + NotifyIcon + автообновление)
├── skills/revit-sep/    # Эталонный системный скилл revit-sep (SKILL.md + references/)
├── installer/           # Скрипт установщика Inno Setup (RevitSEP.iss)
├── setup_sep_cert.ps1   # Одноразовая генерация локального сертификата Authenticode
└── build_and_deploy.ps1 # Единая сборка, подпись, деплой и упаковка RevitSEP_Setup.exe
```

### Требования для сборки
- Windows 10/11 x64, **.NET 8 / 9 SDK**
- Установленные версии Revit (или NuGet `Nice3point.Revit.Api.*`)
- **Inno Setup 6** (`winget install -e --id JRSoftware.InnoSetup`)

```powershell
# 1. (Опционально, 1 раз) Создать локальный сертификат подписи DLL
.\setup_sep_cert.ps1

# 2. Собрать все 5 версий плагина, self-contained app, подписать и упаковать установщик
.\build_and_deploy.ps1 -Deploy -BuildInstaller
```

Готовый установщик появится в `dist\installer\RevitSEP_Setup_v2.0.0.exe`.

---

## Лицензия

[MIT](LICENSE) © 2026 MEP-Core
