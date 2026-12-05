# Sleeper — тихий режим для macOS и Windows

Одна команда переводит компьютер в «тихий режим»: мониторы гаснут до минимума,
экран становится тёплым и серым, система — тёмной и тихой. Обратная команда
возвращает всё как было, потому что Sleeper сначала снимает снимок текущих
настроек.

```bash
sleeper quiet     # тихий режим
sleeper loud      # вернуть как было
sleeper toggle    # переключить
sleeper status    # что сейчас
sleeper doctor    # что поддерживает железо
```

Две реализации с общим контрактом ([docs/CONTRACT.md](docs/CONTRACT.md)):

| | macOS | Windows |
|---|---|---|
| Ядро | Swift, `SleeperKit` | C# / .NET Framework 4.8 |
| Интерфейс | menu bar приложение + CLI | трей + CLI |
| Бинарник | `Sleeper.app` + `sleeper` | один `sleeper.exe` |
| Готовность | собрано и проверено на этом Mac | собрано, **на реальной Windows не запускалось** |

## Что делает тихий режим

| Шаг | macOS | Windows |
|---|---|---|
| Яркость | `DisplayServices` для встроенных и Apple-мониторов, DDC/CI для остальных, гамма-затемнение сверх минимума | DDC/CI (`dxva2`), WMI для внутренней панели, гамма-затемнение |
| Тёплый фильтр | **Night Shift** (системный, с расписанием) + опционально гамма-таблицы | `SetDeviceGammaRamp` (гамма) |
| Обои | плоский серый PNG на все экраны | `IDesktopWallpaper` / BMP |
| Рабочий стол | иконки скрываются через `com.apple.finder` | `HideIcons` + broadcast |
| Оформление | тёмная тема, меньше прозрачности и анимации (последние два — только с Full Disk Access) | реестр `Themes\Personalize` |
| Звук | mute текущего вывода через CoreAudio | `IAudioEndpointVolume` |
| Клавиатура | подсветка в 0 (CoreBrightness) | не поддерживается |
| Питание | `pmset`: Low Power Mode и сон дисплея (нужен root) | `powercfg`: схема «Экономия», таймауты |
| Хуки | свои команды на вход/выход | то же |
| Расписание | LaunchAgent, проверка каждые 5 минут | две задачи в Планировщике |

Всё перечисленное — обратимые изменения: снимок «как было» пишется в `state.json`
**до** применения, и `loud` восстанавливает каждый пункт (в том числе если
приложение упало посреди процесса).

## Установка

### macOS

```bash
cd macos
./scripts/build-app.sh          # соберёт dist/Sleeper.app
./scripts/install.sh            # ~/Applications + symlink CLI
open ~/Applications/Sleeper.app # или включите «Запускать при входе» в меню
```

CLI: `sleeper` (симлинк на `Sleeper.app/Contents/MacOS/sleeper`).

- Иконка в строке меню, горячая клавиша **⌃⌥⌘Q**, ссылки `sleeper://quiet`,
  `sleeper://loud`, `sleeper://toggle`, `sleeper://status`.
- Приложение — агент (`LSUIElement`), в Dock не показывается.
- Энергосбережение требует root: один раз `sudo sleeper enable-power` (создаёт
  `/etc/sudoers.d/sleeper` с разрешением только на два вызова `pmset`;
  удаляется командой `sudo sleeper disable-power`).

### Windows

```powershell
cd windows
dotnet build -c Release          # на macOS нужен NUGET_PACKAGES, см. windows/README.md
```

Готовый файл — `windows/dist/sleeper.exe` (~190 КБ, .NET Framework 4.8, который
уже есть в Windows 10/11). Скопируйте его в постоянное место и запустите без
аргументов — появится значок в трее. Подробности и честный список рисков:
[windows/README.md](windows/README.md).

## Устройство

```
docs/CONTRACT.md        общий контракт: команды, коды выхода, config.json, state.json
macos/                  Swift-пакет: SleeperKit + sleeper (CLI) + SleeperApp + selftest
windows/                C#-проект: sleeper.exe (CLI + трей)
```

Разработка (сборка, тесты, как добавить настройку, отладка): [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

macOS-ядро (`macos/Sources/SleeperKit`):

| Файл | Роль |
|---|---|
| `Displays.swift` | перечисление дисплеев, сопоставление с DDC-шинами по IORegistry |
| `DDC.swift` | DDC/CI через приватные `IOAVService*` (dlsym, без жёсткой линковки) |
| `Brightness.swift` | выбор метода (native → DDC → гамма), снимок и восстановление |
| `Gamma.swift` | затемнение и цветовая температура через гамма-таблицы |
| `Wallpaper.swift` | генерация серого PNG, обои на каждый экран, иконки |
| `Appearance.swift` | тема и доступность через `defaults` + distributed notification |
| `Audio.swift`, `KeyboardBacklight.swift` | CoreAudio и CoreBrightness |
| `Power.swift` | `pmset`, проверка прав, установка sudoers |
| `QuietMode.swift` | сценарий «снимок → состояние → применить → хуки» |
| `Schedule.swift` | окно расписания, LaunchAgent, ручная отмена |
| `ProcessLock.swift` | защита от одновременных запусков CLI/агента/приложения |

## Конфигурация

Файл создаётся при первом запуске:

- macOS: `~/Library/Application Support/Sleeper/config.json`
- Windows: `%APPDATA%\Sleeper\config.json`

```json
{
  "version": 1,
  "quiet": {
    "brightness": {
      "enabled": true,
      "nativeMin": 0.10,
      "ddcMinPercent": 10,
      "softwareDim": 1.0,
      "restoreDelayMs": 400
    },
    "color": { "enabled": false, "kelvin": 3400, "strength": 1.0 },
    "nightshift": { "enabled": true, "strength": 0.55 },
    "wallpaper": { "enabled": true, "color": "#141414", "image": null, "hideDesktopIcons": true },
    "appearance": { "darkMode": true, "reduceTransparency": true, "reduceMotion": true },
    "audio": { "mute": true },
    "keyboard": { "backlightOff": true },
    "power": { "enabled": false, "lowPowerMode": true, "displaySleepMinutes": 5 },
    "hooks": { "enter": [], "exit": [], "timeoutSeconds": 20 }
  },
  "hotkey": { "key": "q", "modifiers": ["control", "option", "command"] },
  "schedule": { "enabled": false, "quietAt": "23:00", "loudAt": "08:00", "days": [] },
  "idle": { "enabled": false, "quietAfterMinutes": 10 },
  "ui": { "notifications": true, "launchAtLogin": false }
}
```

Параметры, которые стоит крутить в первую очередь:

- `brightness.nativeMin` — аппаратная яркость 0…1. **`0` — это чёрный экран, а не
  «тихо»**. Дефолт `0.10` — ровно 10%, ниже которого экран не опускается.
- `brightness.softwareDim` — дополнительное затемнение поверх аппаратного минимума
  (0.05...1.0). По умолчанию `1.0` — выключено, чтобы пол оставался честными 10%.
  Работает через гамму (скриншоты не темнеют): `0.7` — мягко, `0.45` — заметно.
- `brightness.ddcMinPercent` — то же для внешних мониторов с DDC/CI: `0` может
  погасить монитор совсем, начинайте с 5–15.
- `nightshift.strength` — сила системного Night Shift (0…1). `0.55` — тёплый
  вечерний, `0.8` — оранжевый. Тихий режим включает его и на `loud` возвращает
  прежнее состояние (включён/выключен и силу), расписание не сбрасывается.
  Вручную: `sleeper nightshift off` / `on --strength=0.4` / `status`.
- `color.enabled` — второй, гамма-фильтр. По умолчанию выключен: вместе с
  Night Shift получается слишком оранжево. Включайте, если Night Shift мало.
- `color.kelvin` — 3400 тёплый, 2700 очень тёплый, 6500 без фильтра.
  `strength` ослабляет фильтр, если картинка кажется слишком жёлтой.
- `wallpaper.color` — серый `#141414`…`#2a2a2a`; при сильном `softwareDim`
  чёрный фон сливается с интерфейсом.
- `power.enabled` — включайте только после `sudo sleeper enable-power`.
- `idle.enabled` — тихий режим сам включится после простоя и выключится при
  активности (только macOS, приложение должно быть запущено).

## Команды

```
sleeper quiet    [--dry-run] [--json] [--force] [--no-hooks]
sleeper loud     [--dry-run] [--json] [--no-hooks] [--force]
sleeper toggle   [--json]
sleeper status   [--json]
sleeper doctor   [--json]
sleeper config   [--path|--show|--init|--edit]
sleeper nightshift on|off|status [--strength=0.55]
sleeper schedule install|remove|show|tick
sleeper autostart enable|disable|status
sleeper version | help

sudo sleeper enable-power    # разрешить pmset без пароля
sudo sleeper disable-power
```

Коды выхода: `0` — всё применилось, `1` — ошибка, `2` — неверное
использование, `3` — режим включён частично (см. отчёт).

`--dry-run` показывает план и ничего не меняет (и не создаёт конфиг/обои).
`--force` в `quiet` переснимает снимок «как было» — осторожно: после этого старые
значения не восстановить. `--force` в `loud` выбрасывает сохранённый снимок, даже
если не всё удалось вернуть.

Если при `loud` монитор из снимка отключён (или DDC не ответил), снимок
**сохраняется**, а команда завершается кодом 3: подключите монитор и повторите
`sleeper loud`. Иначе аппаратная яркость так и осталась бы нулевой. Повреждённый
`state.json` убирается в `state.json.corrupt`, `loud` возвращает код 1.

## Советы по настройке под этот Mac

1. **Включите DDC/CI в меню M27P6.** Сейчас macOS видит три монитора: встроенный
   и LG UltraFine управляются нативно, а M27P6 отвечает только гаммой. Если в
   OSD монитора включить DDC/CI, яркость станет аппаратной (и `doctor` покажет
   `DDC …%` вместо «только гамма»).
2. **Гамма — ваш главный инструмент.** Она работает даже там, где DDC нет, и не
   влияет на скриншоты и записи экрана. `softwareDim: 0.45` + `kelvin: 3400` —
   хорошая отправная точка.
3. **Хуки вместо рутины.** Например, включить «Не беспокоить» и закрыть Slack:

   ```json
   "hooks": {
     "enter": ["shortcuts run \"Quiet On\"", "osascript -e 'tell application \"Slack\" to quit'"],
     "exit":  ["shortcuts run \"Quiet Off\""]
   }
   ```

   Внутри хуков доступны `SLEEPER_MODE`, `SLEEPER_EVENT`, `SLEEPER_STATE`,
   `SLEEPER_CONFIG`.
4. **Расписание + ручная отмена.** `sleeper schedule install` и
   `"schedule": {"enabled": true, "quietAt": "23:00", "loudAt": "08:00"}`.
   Если ночью нажать `sleeper loud`, режим не вернётся до конца окна.
5. **Stream Deck / Shortcuts / Raycast** — просто открывайте
   `sleeper://quiet` и `sleeper://toggle`, ничего настраивать не нужно.
6. **Сначала `--dry-run`.** `sleeper quiet --dry-run` показывает, какие шаги
   реально доступны на вашем железе, до первого затемнения.

## Проверка

```bash
cd macos
swift run sleeper-selftest   # 74 проверки: конфиг, гамма, расписание, состояние
swift build -c release --product sleeper --product SleeperApp
```

`swift test`/XCTest здесь недоступны (установлены только Command Line Tools),
поэтому тесты — обычный исполняемый файл: 81 проверка, включая запуск процессов
(большой вывод, stderr, таймаут).

На этой машине проверено вживую: вход и выход из тихого режима с восстановлением
яркости, обоев, иконок, звука и подсветки; DDC на LG (59/100); чтение и сброс
гамма-таблиц на всех трёх дисплеях; расписание (`tick` внутри/вне окна, ручная
отмена, сохранение `trigger` при повторном `quiet`); URL-схема
`sleeper://toggle`; установка и удаление LaunchAgent; отказ восстановления при
отключённом мониторе (exit 3, снимок сохранён) и `loud --force`; повреждённый
`state.json` (exit 1, файл уходит в `state.json.corrupt`); неизвестный флаг
(exit 2); `--dry-run` не создаёт конфиг и обои.

## Ограничения

- **Windows-часть не запускалась на Windows.** Сборка проходит, API сверены с
  документацией, но поведение DDC/WMI/COM на реальном железе не подтверждено.
- DDC зависит от монитора и кабеля: часть мониторов требует включить DDC/CI, а
  переходники (доки, KVM) часто его не пропускают.
- Гамма-затемнение игнорируется частью HDR-приложений и полноэкранных игр.
- Тема и «меньше прозрачности» в уже открытых приложениях иногда применяются
  после перезапуска — это поведение самих приложений.
- macOS не даёт менять `reduceTransparency`/`reduceMotion` в
  `com.apple.universalaccess` без **Full Disk Access**. Sleeper проверяет
  запись и честно пишет «недоступно»; чтобы включить, выдайте Full Disk Access
  терминалу (для CLI) или `Sleeper.app` в Настройки → Конфиденциальность.
- Восстановление обоев работает для статических обоев; динамические темы могут
  вернуться не к тому же кадру.
- Если монитор отключён в момент `loud`, снимок не удаляется (exit 3) — иначе
  аппаратную яркость этого монитора не вернуть после повторного подключения.
- `idle`-режим живёт только в приложении (CLI его не отслеживает).
