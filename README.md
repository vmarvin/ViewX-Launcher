# ViewX Launcher

## Русский

**ViewX Launcher** — это простое WPF-приложение для запуска авторизации в ViewX / ClearSCADA. Приложение позволяет вводить имя системы, логин и пароль, а затем выполнять вход в клиенте ViewX так же, как это делает пользователь: через диалог входа ViewX, которым управляет **UI Automation**.

Интерфейс автоматически отображается на русском языке, если русская локаль указана в языковых настройках системы; во всех остальных случаях используется английский.

### Возможности

- Ввод системы, логина и пароля в графической форме.
- Автоматическая подстановка фокуса ввода при запуске.
- Поддержка клавиши **Enter**:
  - в полях **Система** и **Логин** — переход к следующему полю;
  - в поле **Пароль** — запуск авторизации.
- Двуязычный интерфейс: русский при русской системной UI-культуре, английский во всех остальных случаях.
- Сохранение введённых значений в INI-файл рядом с исполняемым файлом.
- Автоматический запуск `SE.Scada.ViewX.exe`, если клиент ещё не запущен, и ожидание готовности его главного окна.
- Управление клиентом ViewX через **UI Automation** (`System.Windows.Automation`), без COM-интерфейса `ViewX.Application`.
- Вход в одну конкретную систему или сразу во все системы (пункт **All Systems** в диалоге входа ViewX).
- Чтение сообщений ViewX об ошибках входа и показ их в области сообщений лаунчера.
- Режим **Attach to process** для автоматического повторного логина после завершения `SE.Scada.ViewX.exe`.
- Использование одной из двух схем запуска:
  - если поле **Система** заполнено конкретным значением — вход выполняется только в эту систему;
  - если поле **Система** пустое или содержит `*` — вход выполняется сразу во все системы, доступные в диалоге входа ViewX.
- Считается, что авторизация успешна, если хотя бы один логон прошёл успешно.
- Сохранение состояния чекбокса `Перезапускать ViewX через` в INI-файл.
- Сохранение настроек при закрытии приложения.
- Поддержка сборки в **монолитный single-file exe**.
- Настроенная иконка приложения.

### Системные требования

- Windows.
- Установленный клиент ClearSCADA / Geo SCADA Expert (`SE.Scada.ViewX.exe`); проверено на версиях 6.81 (2019) и 6.88 (2025 R2).
- .NET 10 runtime не нужен при публикации в self-contained режиме.
- Клиент ViewX должен быть запущен от того же пользователя и в том же сеансе, что и лаунчер: UI Automation не может управлять приложением с более высокими правами.

### Как выполняется вход

1. Лаунчер ищет процесс `SE.Scada.ViewX` в текущем сеансе пользователя. Если процесса нет, `SE.Scada.ViewX.exe` запускается. Путь определяется так: у уже запущенного экземпляра, затем из реестра (`HKLM\SOFTWARE\Schneider Electric\ClearSCADA` → `InstallLocationClient` / `InstallLocationClientx86`), затем из стандартных каталогов (`%ProgramFiles%\Schneider Electric\ClearSCADA Client`, `...\ClearSCADA`, `%ProgramFiles(x86)%\...`) и, наконец, поиском самого нового клиента в каталогах `Schneider Electric\*`.
2. Ожидается главное окно ViewX (`AutomationId = mainWindow`) и кнопка входа (`logOnButton`).
3. Открывается диалог входа ViewX. Диалог, оставшийся от предыдущей попытки, предварительно закрывается, чтобы вход начинался с чистого состояния.
4. В списке систем (`AID_LogOn_Systems`) выбирается нужная система; для режима `*` — пункт **All Systems**.
5. Заполняются поля `AID_LogOn_UserName` и `AID_LogOn_Password`, затем нажимается кнопка `AID_LogOn_LogOn`.
6. Ожидается результат: если диалог закрылся — вход выполнен; если ViewX показал диалог ошибки (`AID_LogOnError_Ok`), причины читаются и показываются пользователю.
7. При успешном входе окно ViewX поднимается поверх остальных окон, а при включённом режиме attach лаунчер ждёт завершения ViewX, чтобы повторить вход.

Выход выполняется кнопкой выхода в ViewX: она открывает диалог безопасности ViewX в режиме «Log Off», поэтому лаунчер подтверждает выход кнопкой внутри этого диалога, дожидается закрытия диалога и завершения сеанса, затем закрывает окно ViewX и завершает свою работу. Если вход не выполнялся, показывается сообщение об ошибке.

### Ограничения UI Automation

- Список систем берётся из диалога входа ViewX, поэтому войти можно только в систему, которая видна в этом списке (в `Systems.xml`: `type="SCX"`, `enabled="true"`, `visibleInViewX="true"`). Для системы, отсутствующей в списке, выводится сообщение об ошибке.
- Сценарий опирается на `AutomationId` элементов ViewX (`mainWindow`, `logOnButton`, `AID_LogOn_Systems`, `AID_LogOn_UserName`, `AID_LogOn_Password`, `AID_LogOn_LogOn`, `AID_LogOnError_Ok` и другие). При обновлении ViewX эти идентификаторы нужно проверить.
- Автоматические повторные попытки входа не выполняются: каждая попытка — одно нажатие **Log On**. Повторные попытки с неверным паролем могли бы привести к блокировке учётной записи.

### Файлы конфигурации

#### INI-файл

Рядом с исполняемым файлом создаётся файл с тем же именем, но расширением `.ini`.

Пример:

```ini
System=*
Login=operator
AttachToProcess=True
```

Если поле **Система** пустое, при нажатии **Вход** приложение автоматически заменяет его на `*` и включает режим входа во все системы.
Если включён чекбокс **Перезапускать ViewX через**, после успешного логина приложение отслеживает процесс `SE.Scada.ViewX.exe` и повторяет авторизацию после его завершения.

#### Systems.xml

Используется файл:

`%ProgramData%\Schneider Electric\ClearSCADA\Systems.xml`

Из него клиент ViewX строит список систем в диалоге входа, а лаунчер читает его, чтобы:

- проверить, что подходящие системы вообще есть (иначе выводится сообщение «Не найдены подходящие системы…»);
- отличить пункт **All Systems** от конкретной системы, если интерфейс ViewX локализован.

Отбираются элементы `System`, у которых одновременно указаны свойства:

- `type="SCX"`
- `enabled="true"`
- `visibleInViewX="true"`

В качестве имени системы используется атрибут `name`.

### Логика работы

1. Пользователь вводит систему, логин и пароль.
2. Если поле **Система** заполнено:
   - вход выполняется только в указанную систему.
3. Если поле **Система** пустое или содержит `*`:
   - выполняется вход во все системы (пункт **All Systems**).
4. Если хотя бы один логон успешен:
	  - настройки системы, логина и режима attach сохраняются в `.ini`.
5. Настройки также сохраняются при закрытии приложения.
6. Сообщения ViewX и ошибки отображаются в текстовом поле под кнопкой **Вход**.

### Управление

- **Система** — имя системы.
- **Логин** — имя пользователя.
- **Пароль** — пароль пользователя.
- **Перезапускать ViewX через** — включает отслеживание завершения `SE.Scada.ViewX.exe` и повторный логон через указанное число секунд.
- **Выход после** — включает автоматический выход после указанного числа минут бездействия.
- **Вход** — запуск авторизации.
- **Выход** — выполняет выход из систем, закрывает ViewX, останавливает фоновые режимы attach/exit-after и закрывает приложение.

### Сборка

#### Публикация single-file exe

Проект настроен на сборку в один исполняемый файл.

Команда публикации:

```powershell
dotnet publish -c Release
```

Результат будет доступен в папке публикации для `win-x64`.

### Иконка приложения

Иконка приложения взята из `ClientConfig.exe` клиента ClearSCADA (в Geo SCADA Expert 2025 R2 это `C:\Program Files\Schneider Electric\ClearSCADA Client\ClientConfig.exe`) и сохранена в проекте как `app.ico`, поэтому путь к установленному клиенту при сборке не требуется.

### Технические детали

- UI построен на WPF.
- Взаимодействие с ViewX реализовано в `ViewXAutomation.cs` через UI Automation (`UIAutomationClient` из состава WPF): лаунчер работает с деревом элементов ViewX по `AutomationId`.
- COM-ссылка на библиотеку типов ViewX (`ViewX.Application`) удалена: в ClearSCADA 2019 этот класс не зарегистрирован в системе, поэтому прежний способ входа не работал.
- Основная логика окна находится в `MainWindow.xaml.cs`.
- Вход и выход выполняются в фоновом потоке, кнопки блокируются на время операции, поэтому окно лаунчера остаётся отзывчивым во время подключения.
- Для чтения XML используется `System.Xml.Linq`.
- Таймауты: запуск ViewX — 60 секунд, открытие диалога входа — 20 секунд, ожидание ответа на вход — 150 секунд, выход — 60 секунд.
- Лаунчер собирается под `win-x64`, клиент ViewX — 32-битный; UI Automation работает между процессами разной разрядности.

### Структура проекта

- `MainWindow.xaml` — форма приложения.
- `MainWindow.xaml.cs` — логика UI, INI-настройки, режимы attach и exit-after.
- `ViewXAutomation.cs` — слой UI Automation для запуска ViewX, входа и выхода.
- `ViewX Launcher.csproj` — настройки проекта и публикации.
- `app.ico` — иконка приложения.

### Возможные ошибки

- **Не удалось найти или запустить SE.Scada.ViewX.exe**
  - проверьте, что клиент ClearSCADA установлен.
- **Не найдены подходящие системы в Systems.xml**
  - проверьте наличие файла `Systems.xml` и атрибутов нужных систем.
- **Система "…" отсутствует в списке входа ViewX**
  - система должна быть включена в `Systems.xml` и видима в ViewX.
- **В диалоге входа ViewX не найден пункт для входа во все системы**
  - проверьте список систем в диалоге входа ViewX.
- **Не удалось открыть диалог входа ViewX**
  - возможно, в ViewX уже открыт другой модальный диалог.
- **ViewX не ответил за отведённое время**
  - проверьте доступность сервера и повторите попытку.
- **Не удалось выполнить вход ни в одну систему**
  - в сообщении приводятся причины, полученные от ViewX.
- **Не удалось выполнить выход ни из одной системы**
  - вход не выполнялся либо сеанс уже завершён.
- **Не удалось открыть диалог выхода ViewX**
  - в ViewX уже открыт другой модальный диалог.
- **ViewX не завершил выход за отведённое время**
  - проверьте соединение с сервером и повторите попытку.
- **Заполните поле "Логин"**
  - логин обязателен для запуска авторизации.

---

## English

**ViewX Launcher** is a simple WPF application for launching ViewX / ClearSCADA logon sessions. The app lets the user enter a system name, username, and password, then log on to the ViewX client the same way a person would: through the ViewX logon dialog, driven by **UI Automation**.

The interface automatically switches to Russian when the system UI language is Russian; in all other cases, English is used.

### Features

- Graphical input fields for system, username, and password.
- Automatic initial focus when the app starts.
- **Enter** key support:
  - in **System** and **Login** fields — moves focus to the next field;
  - in **Password** field — starts the logon process.
- Bilingual interface: Russian when the system UI culture is Russian, English in all other cases.
- Saves entered values to an INI file next to the executable.
- Starts `SE.Scada.ViewX.exe` automatically when the client is not running and waits for its main window.
- Drives the ViewX client through **UI Automation** (`System.Windows.Automation`), without the `ViewX.Application` COM interface.
- Logs on to a single system or to all systems at once (the **All Systems** entry of the ViewX logon dialog).
- Reads ViewX logon error messages and shows them in the launcher message area.
- The **Attach to process** option automatically repeats logon when `SE.Scada.ViewX.exe` exits.
- Two launch modes:
  - if **System** contains a specific value — log on only to that system;
  - if **System** is empty or contains `*` — log on to all systems offered by the ViewX logon dialog.
- Logon is considered successful if at least one attempt succeeds.
- The checkbox state is saved to the INI file and on application close.
- Built as a monolithic single-file executable.
- Custom application icon.

### Requirements

- Windows.
- An installed ClearSCADA / Geo SCADA Expert client (`SE.Scada.ViewX.exe`); tested with 6.81 (2019) and 6.88 (2025 R2).
- No .NET 10 runtime required when published as self-contained.
- The ViewX client must run under the same user and in the same session as the launcher: UI Automation cannot drive an application that runs with higher privileges.

### How logon works

1. The launcher looks for a `SE.Scada.ViewX` process in the current user session. If there is none, `SE.Scada.ViewX.exe` is started. Its path is resolved from a running instance, then from the registry (`HKLM\SOFTWARE\Schneider Electric\ClearSCADA` → `InstallLocationClient` / `InstallLocationClientx86`), then from the standard folders (`%ProgramFiles%\Schneider Electric\ClearSCADA Client`, `...\ClearSCADA`, `%ProgramFiles(x86)%\...`), and finally by searching for the newest client under `Schneider Electric\*`.
2. The launcher waits for the ViewX main window (`AutomationId = mainWindow`) and the Log On button (`logOnButton`).
3. The ViewX logon dialog is opened. A dialog left over from a previous attempt is closed first so that logon always starts from a clean state.
4. The requested system is selected in the system list (`AID_LogOn_Systems`); for `*` the **All Systems** entry is selected.
5. The `AID_LogOn_UserName` and `AID_LogOn_Password` fields are filled in, then the `AID_LogOn_LogOn` button is invoked.
6. The result is awaited: if the dialog closes, logon succeeded; if ViewX shows its error dialog (`AID_LogOnError_Ok`), the reasons are read and displayed.
7. On success the ViewX window is brought to the foreground, and when the attach mode is enabled the launcher waits for ViewX to exit so that logon can be repeated.

Logoff uses the ViewX Log Off button: it opens the ViewX security dialog in Log Off mode, so the launcher confirms logoff with the button inside that dialog, waits for the dialog to close and the session to end, then closes the ViewX window and exits. If no logon was performed, an error message is shown.

### UI Automation limitations

- The system list comes from the ViewX logon dialog, so logon is possible only for a system that is visible there (in `Systems.xml`: `type="SCX"`, `enabled="true"`, `visibleInViewX="true"`). A system that is not in the list produces an error message.
- The scenario relies on ViewX `AutomationId` values (`mainWindow`, `logOnButton`, `AID_LogOn_Systems`, `AID_LogOn_UserName`, `AID_LogOn_Password`, `AID_LogOn_LogOn`, `AID_LogOnError_Ok`, and others). These must be re-checked when ViewX is updated.
- There are no automatic logon retries: each attempt is a single **Log On** click. Retrying with a wrong password could lock the user account.

### Configuration files

#### INI file

The app creates an INI file next to the executable with the same base name and the `.ini` extension.

Example:

```ini
System=*
Login=operator
AttachToProcess=True
```

If the **System** field is empty, pressing **LogOn** automatically replaces it with `*` and switches the app to the all-systems mode.
If **Attach to process** is enabled, the app monitors `SE.Scada.ViewX.exe` after a successful logon and repeats the logon when the process exits.

#### Systems.xml

The app uses:

`%ProgramData%\Schneider Electric\ClearSCADA\Systems.xml`

ViewX builds its logon system list from this file, and the launcher reads it to:

- verify that eligible systems exist (otherwise the "No matching systems…" message is shown);
- tell the **All Systems** entry apart from a real system when the ViewX UI is localized.

It selects `System` elements where all of the following attributes match:

- `type="SCX"`
- `enabled="true"`
- `visibleInViewX="true"`

The system name is taken from the `name` attribute.

### Workflow

1. The user enters system, login, and password.
2. If **System** is filled:
   - the app logs on only to that system.
3. If **System** is empty or set to `*`:
   - the app logs on to all systems (**All Systems**).
4. If at least one logon succeeds:
	  - the system, login, and attach mode values are saved to the `.ini` file.
5. Settings are also saved when the app closes.
6. ViewX messages and errors are shown in the text field below the **LogOn** button.

### Controls

- **System** — system name.
- **Login** — user name.
- **Password** — user password.
- **Restart ViewX after** — monitors `SE.Scada.ViewX.exe` and repeats logon after the specified number of seconds.
- **Exit after** — enables automatic exit after the specified number of minutes of inactivity.
- **LogOn** — starts the logon process.
- **Exit** — logs off, closes ViewX, stops the attach/exit-after background modes, and closes the application.

### Build

#### Single-file publish

The project is configured to publish as a single executable.

Publish command:

```powershell
dotnet publish -c Release
```

The result is placed in the publish folder for `win-x64`.

### Application icon

The app icon is taken from the ClearSCADA client's `ClientConfig.exe` (in Geo SCADA Expert 2025 R2: `C:\Program Files\Schneider Electric\ClearSCADA Client\ClientConfig.exe`) and stored in the project as `app.ico`, so no installed client path is needed at build time.

### Technical details

- UI is implemented with WPF.
- ViewX interaction lives in `ViewXAutomation.cs` and uses UI Automation (`UIAutomationClient` from WPF), locating ViewX elements by `AutomationId`.
- The COM type library reference to `ViewX.Application` has been removed: in ClearSCADA 2019 that class is not registered in the system, so the previous logon approach did not work.
- The window logic is in `MainWindow.xaml.cs`.
- Logon and logoff run on a background thread and the buttons are disabled during the operation, so the launcher window stays responsive while connecting.
- XML parsing uses `System.Xml.Linq`.
- Timeouts: ViewX start — 60 seconds, logon dialog — 20 seconds, logon response — 150 seconds, logoff — 60 seconds.
- The launcher is built for `win-x64` while the ViewX client is 32-bit; UI Automation works across processes of different bitness.

### Project structure

- `MainWindow.xaml` — application window layout.
- `MainWindow.xaml.cs` — UI logic, INI settings, attach and exit-after modes.
- `ViewXAutomation.cs` — UI Automation layer for starting ViewX, logon, and logoff.
- `ViewX Launcher.csproj` — project and publish settings.
- `app.ico` — application icon.

### Common errors

- **SE.Scada.ViewX.exe could not be found or started**
  - verify that the ClearSCADA client is installed.
- **No matching systems were found in Systems.xml**
  - verify that the file exists and that matching systems have the required attributes.
- **System "…" is not available in the ViewX logon list**
  - the system must be enabled in `Systems.xml` and visible in ViewX.
- **The ViewX logon dialog has no entry for logging on to all systems**
  - check the system list of the ViewX logon dialog.
- **The ViewX logon dialog could not be opened**
  - another modal dialog may already be open in ViewX.
- **ViewX did not respond in time**
  - check server availability and try again.
- **Failed to log on to any system**
  - the message lists the reasons reported by ViewX.
- **Failed to log off from any system**
  - no logon was performed or the session has already ended.
- **The ViewX log off dialog could not be opened**
  - another modal dialog may already be open in ViewX.
- **ViewX did not finish logging off in time**
  - check the server connection and try again.
- **Please fill in the Login field**
  - login is required to start the process.
