# Как работать с проектом

Практическая шпаргалка: что где лежит, как собрать, как проверить и как добавить
новую настройку. Пользовательская часть — в [../README.md](../README.md).

## Стек

| Часть | Что используется | Ограничения среды |
|---|---|---|
| macOS | Swift 6.4 (Command Line Tools, **без Xcode**), SwiftPM | `swift test`/XCTest недоступны → тесты это отдельный бинарник `sleeper-selftest` |
| macOS UI | AppKit (`NSStatusItem`), Carbon hotkey, UserNotifications | приложение — агент `LSUIElement`, собирается вручную в `.app` |
| macOS системные API | DisplayServices, IOAVService (DDC), CoreGraphics gamma, CoreAudio, CoreBrightness, `pmset`, `defaults` | приватные символы берутся через `dlsym`, без жёсткой линковки |
| Windows | C# 8, .NET Framework 4.8, WinForms | собирается кросс-компиляцией на macOS, **на Windows не запускалось** |
| Сборка | `make`, shell-скрипты | — |

## Ежедневный цикл (macOS)

```bash
cd macos

swift build                       # быстрая проверка компиляции
swift run sleeper-selftest        # 86 проверок: конфиг, гамма, расписание, shell
./scripts/build-app.sh debug      # .app в macos/dist (debug)
./scripts/install.sh              # копирует в ~/Applications + symlink ~/.local/bin/sleeper
killall SleeperApp; open ~/Applications/Sleeper.app   # перезапуск меню-бара
```

Либо коротко из корня: `make mac-test`, `make mac-app`, `make mac-install`.

Важно: `sleeper` в `PATH` — симлинк на **установленный** бандл
(`~/Applications/Sleeper.app/Contents/MacOS/sleeper`). Для проверки свежей сборки без
переустановки используй бинарь из `.build`:

```bash
BIN=$(swift build --show-bin-path)
$BIN/sleeper quiet --dry-run
$BIN/sleeper doctor
```

## Где смотреть, когда что-то не так

| Симптом | Куда смотреть |
|---|---|
| Непонятно, что поддерживает железо | `sleeper doctor` (и `sleeper doctor --json`) |
| Что именно сделает `quiet` | `sleeper quiet --dry-run` |
| Почему шаг провалился | `~/Library/Application Support/Sleeper/sleeper.log` |
| Режим «залип» | `sleeper status`, `~/Library/Application Support/Sleeper/state.json` |
| Битый state | файл уезжает в `state.json.corrupt`, `loud` возвращает код 1 |
| Расписание не срабатывает | `sleeper schedule show`, `launchctl print gui/$(id -u)/com.sleeper.schedule` |
| Монитор без DDC | `doctor` пишет «только гамма» → включить DDC/CI в OSD монитора |

Коды выхода: `0` — всё применилось, `1` — жёсткая ошибка (битый конфиг/state),
`2` — неверный флаг/команда, `3` — режим применён/снят частично (детали в отчёте).

## Как добавить новую настройку

Порядок слоёв, чтобы ничего не забыть (на примере недавнего Night Shift):

1. **`Sources/SleeperKit/Config.swift`** — структура настроек + значения по
   умолчанию в `init(from:)` (обязательно оба места) + при необходимости clamp в
   `sanitized()`.
2. **`Sources/SleeperKit/State.swift`** — что запомнить «как было» (опциональное
   поле, чтобы старые state-файлы читались).
3. **Новый модуль** `Sources/SleeperKit/<Feature>.swift` — `snapshot()`,
   `apply(_:report:)`, `restore(_:report:)`. Все три обязательны: без `restore`
   `loud` не вернёт состояние.
4. **`Sources/SleeperKit/QuietMode.swift`** — вызов в `applyAll` и в `exit`
   (снимок — в ветке свежего снимка `enter`).
5. **`Sources/SleeperKit/Doctor.swift`** — строка диагностики.
6. **`Sources/sleeper-selftest/main.swift`** — проверка дефолтов/логики; прогнать
   `swift run sleeper-selftest`.
7. **`docs/CONTRACT.md`** и **`README.md`** — схема и описание.
8. **Windows** (`windows/Config.cs`, `Modes.cs`) — либо реализовать, либо явно
   записать «не поддерживается» в `windows/README.md`.

Если шаг может не сработать (нет прав, нет железа) — не бросать исключение, а
писать `report.add(id, false, "почему")` или `report.skipped(...)`: `quiet`
продолжает работу, а `loud` не удаляет снимок.

## Иконка

По умолчанию `.app` собирается без иконки, а в строке меню рисуется SF Symbol «луна».

**Иконка приложения.** Нужен квадратный PNG, лучше 1024×1024:

```bash
cd macos
./scripts/make-icon.sh ~/Downloads/icon.png   # → resources/AppIcon.icns
./scripts/build-app.sh release && ./scripts/install.sh
```

`Info.plist` уже содержит `CFBundleIconFile=AppIcon`, а `build-app.sh` копирует
`resources/AppIcon.icns` в бандл, если файл существует. Без файла всё собирается как
раньше.

**Иконка в строке меню (опционально).** Положи в `resources/`:

- `MenuBarIcon.png` — обычный режим,
- `MenuBarIconQuiet.png` — тихий режим.

Это монохромные PNG с прозрачностью, ~44×44 px: macOS сама перекрашивает
template-изображение под светлую/тёмную тему. Если файлов нет — используется SF Symbol.

**Windows.** Положи `windows/icon.ico` — `Sleeper.csproj` подхватит его сам
(`<ApplicationIcon Condition="Exists('icon.ico')">`).

## Проверка UI без скриншотов

Скриншот экрана требует разрешения Screen Recording, поэтому окно настроек можно
отрисовать изнутри приложения в PDF:

```bash
./dist/Sleeper.app/Contents/MacOS/SleeperApp --snapshot /tmp/settings.pdf
sips -s format png /tmp/settings.pdf --out /tmp/settings.png
```

Окно открывается в светлой теме и сразу закрывается после дампа. Полезно, когда
меняешь вёрстку `SettingsWindow.swift`.

## Тесты

Тесты — обычный исполняемый таргет (`Sources/sleeper-selftest`), потому что в
системе нет XCTest:

```bash
cd macos
swift run sleeper-selftest            # все проверки
```

Формат: `group("название") { ... }` + `check/equal/approx`. Новая проверка — это
`group` с утверждениями; при падении печатается строка файла.

## Windows

```bash
cd windows
export NUGET_PACKAGES="$PWD/.nuget" DOTNET_CLI_HOME="$PWD/.dhome"   # иначе NuGet пишет в ~/.nuget
dotnet build -c Release
# результат: windows/dist/sleeper.exe (200 КБ, .NET Framework 4.8)
```

`NUGET_PACKAGES` обязателен только в этом окружении; на обычной Windows достаточно
`dotnet build -c Release`. Запуска и отладки на Windows нет — любые изменения
Windows-кода проверяются только сборкой и чтением, что отражено в отчётах.

## Git и релиз

- Ветка одна — `main`, remote `origin` → https://github.com/themoretheless/sleeper.
- Перед коммитом прогоняй ворота: `swift build`, `swift run sleeper-selftest`,
  `dotnet build -c Release`.
- Сборки (`macos/.build`, `windows/.nuget`, `bin/obj`, `dist`) — в `.gitignore`.
- Версия лежит в `Sources/SleeperKit/QuietMode.swift` (`sleeperVersion`) и в
  `resources/Info.plist`; при релизе меняются вместе.
