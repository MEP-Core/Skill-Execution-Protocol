<p align="center">
  <img src="docs/assets/sep_logo.jpg" alt="SEP Logo" width="120" style="border-radius: 20px;" />
</p>

<h1 align="center">SEP — Менеджер скиллов и MCP для ИИ-агентов</h1>

<p align="center">
  <strong>Единая платформа в системном трее Windows для гибкого управления Markdown-скиллами (`SKILL.md`) и MCP-серверами сразу во всех установленных ИИ-клиентах — без ручной правки JSON-конфигов.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%20x64-F28C28?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-8.0%20Self--Contained-151C28?style=flat-square" alt=".NET" />
  <img src="https://img.shields.io/badge/Version-v2.0.0-22C55E?style=flat-square" alt="Version" />
  <img src="https://img.shields.io/badge/License-MIT-64748B?style=flat-square" alt="License" />
</p>

---

## Зачем нужен SEP?

Когда работаешь сразу в нескольких ИИ-клиентах (**Antigravity, Claude Code, Claude Desktop, Cursor, VS Code, Windsurf, Gemini CLI, Codex**), скиллы и MCP-серверы разбросаны по десяткам разных папок и JSON/TOML-файлов, дублируются, устаревают и раздувают контекст модели лишними инструментами.

**SEP (Skill-Execution Protocol)** собирает всё управление в одном лёгком окне в системном трее:
- **Единый менеджер скиллов:** автоматически подхватывает все твои локальные скиллы из всех ИИ-агентов, хранит безопасную копию в сейфе и по кнопке **«ОК»** раскладывает выбранные скиллы сразу по всем клиентам.
- **Автообновление скиллов с GitHub на лету:** проверяет свежие версии скиллов (как из официального каталога `skills_catalog.json`, так и из любых подключённых пользователем GitHub-репозиториев) и обновляет их в один клик.
- **Гибкий мульти-MCP конфигуратор:** включай один MCP, несколько одновременно или выключай все сразу — с автоимпортом уже настроенных MCP из твоих ИИ-клиентов, добавлением новых по JSON или файлу и атомарной синхронизацией с резервным копированием `.sep.bak`.
- **Автономная работа и отключаемая встроенная интеграция:** платформой можно пользоваться исключительно как чистым менеджером скиллов и MCP (встроенная интеграция включается и выключается одним тумблером без прав администратора).

---

## Интерфейс платформы

<table>
  <tr>
    <td align="center" width="50%">
      <strong>Управление скиллами и автообновление</strong><br/>
      <sub>Автоподхват локальных скиллов, фильтры по категориям, импорт папок и GitHub-репозиториев, обновление в 1 клик</sub><br/><br/>
      <img src="docs/assets/sep_tray_release.png" alt="SEP Tray Skills" width="330" />
    </td>
    <td align="center" width="50%">
      <strong>Гибкий выбор используемых MCP</strong><br/>
      <sub>Включай один, несколько MCP сразу или ни одного + синхронизация с выбранными ИИ-клиентами</sub><br/><br/>
      <img src="docs/assets/sep_tray_mcp.png" alt="SEP Tray MCP" width="330" />
    </td>
  </tr>
</table>

### Что нового в v2.0.0
- **Единый мульти-MCP менеджер:** выбор любых комбинаций MCP-серверов, автоимпорт из **Antigravity, Claude Code, Claude Desktop, VS Code, Cursor, Windsurf, Gemini CLI и Codex**, добавление новых MCP вставкой JSON из README или через выбор файла (`.exe` / `.js` / `.py` / URL), безопасная запись конфигов с автоматическим бэкапом `.sep.bak` и сохранением выключенных серверов в сейфе.
- **Универсальный автоподхват всех скиллов пользователя:** панель автоматически находит все скиллы (`SKILL.md`) во всех папках ИИ-агентов, сохраняет их в локальный сейф `%LocalAppData%\RevitSEP\skills` (ни один выключенный скилл не пропадает) и позволяет добавлять свои папки и GitHub-ссылки.
- **Динамический каталог и автообновление скиллов:** автоматическая подгрузка новых релизных скиллов из `skills_catalog.json` и проверка обновлений по `VERSION` без лимитов GitHub API.
- **Гибкое управление встроенной интеграцией:** включение и выключение в один клик без прав администратора.
- **Полная поддержка кириллических путей Windows:** установка бинарников в системную ASCII-папку и чистый UTF-8 без BOM во всех манифестах и конфигах.
- **CLI-управление (`sep`):** автоматизация раскладки скиллов, проверки обновлений и переключения MCP прямо из терминала.

---

## Быстрый старт (Установка в 3 клика)

1. Скачай и запусти **`RevitSEP_Setup_v2.0.0.exe`** из раздела [**Releases**](../../releases/latest) (внутри уже встроен self-contained `.NET 8`, ничего дополнительно ставить не нужно).
2. Открой иконку **SEP** в системном трее Windows.
3. Отметь нужные скиллы и MCP-серверы, выбери целевые ИИ-клиенты и нажми **«ОК»** — SEP сам скачает свежие версии и синхронизирует все конфиги.

### Доступные скиллы в каталоге v2.0.0
| Скилл | Назначение | Репозиторий |
|---|---|---|
| **`revit-ios-families`** | Создание, параметризация и проверка инженерных семейств (RFA) ИОС (ОВ, ВК, ЭОМ, СС) | [MEP-Core/revit-ios-families](https://github.com/MEP-Core/revit-ios-families) |
| **`revit-ios-modeling`** | Моделирование и оформление инженерных сетей по DWG/DXF, листы, спецификации | [MEP-Core/revit-ios-modeling](https://github.com/MEP-Core/revit-ios-modeling) |

*(Плюс любые собственные локальные скиллы и сторонние GitHub-репозитории со `SKILL.md` — добавляются кнопкой **`+ Свой`** и обновляются автоматически.)*

---

## Поддерживаемые ИИ-клиенты

| ИИ-клиент | Синхронизация скиллов | Синхронизация MCP |
|---|---|---|
| **Antigravity** | `~/.gemini/config/skills/` | `~/.gemini/config/mcp_config.json` |
| **Claude Code** | `~/.claude/skills/` | `~/.claude.json` *(только `mcpServers`)* |
| **Claude Desktop** | — | `%AppData%\Claude\claude_desktop_config.json` |
| **VS Code (Copilot)** | — | `%AppData%\Code\User\mcp.json` *(ключ `servers`)* |
| **Cursor** | `~/.cursor/skills/` | `~/.cursor/mcp.json` |
| **Windsurf** | `~/.codeium/windsurf/skills/` | `~/.codeium/windsurf/mcp_config.json` |
| **Gemini CLI** | `~/.gemini/skills/` | `~/.gemini/settings.json` |
| **OpenAI Codex** | `~/.codex/skills/` | `~/.codex/config.toml` |
| **Общий стандарт `.agents`** | `~/.agents/skills/` | — |

---

## Основные команды CLI (`sep`)

```powershell
# Список и чтение активных скиллов
sep skills list --all
sep skills read <skillName>

# Проверить и обновить все GitHub-скиллы на лету
sep skills update

# Разложить выбранные скиллы во все найденные ИИ-клиенты
sep setup-agent

# Управление MCP-серверами из терминала
sep mcp-config list
sep mcp-config enable <serverId>
sep mcp-config disable <serverId>
sep mcp-config sync
```

---

## Лицензия

[MIT](LICENSE) © 2026 MEP-Core
