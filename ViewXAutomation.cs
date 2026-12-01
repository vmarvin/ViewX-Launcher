using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace VX_Launcher
{
    /// <summary>
    /// Итог операции входа в ViewX через UI Automation.
    /// </summary>
    internal enum ViewXLogOnOutcome
    {
        /// <summary>Вход выполнен (полностью или частично).</summary>
        Success,

        /// <summary>ViewX сообщил об ошибке входа.</summary>
        Failure,

        /// <summary>Не удалось найти или запустить SE.Scada.ViewX.exe.</summary>
        ViewXNotFound,

        /// <summary>Запрошенной системы нет в списке систем ViewX.</summary>
        SystemNotFound,

        /// <summary>В списке систем ViewX нет пункта для входа во все системы.</summary>
        AllSystemsNotFound,

        /// <summary>Диалог входа ViewX не открылся.</summary>
        DialogNotOpened,

        /// <summary>ViewX не ответил за отведённое время.</summary>
        TimedOut,

        /// <summary>Ошибка UI Automation.</summary>
        AutomationError
    }

    /// <summary>
    /// Результат операции входа в ViewX.
    /// </summary>
    internal sealed class ViewXLogOnResult
    {
        /// <summary>
        /// Создаёт результат операции входа.
        /// </summary>
        /// <param name="outcome">Итог операции.</param>
        /// <param name="details">Сообщения, полученные от ViewX (например, причины отказа).</param>
        public ViewXLogOnResult(ViewXLogOnOutcome outcome, IReadOnlyList<string>? details = null)
        {
            Outcome = outcome;
            Details = details ?? Array.Empty<string>();
        }

        /// <summary>
        /// Итог операции.
        /// </summary>
        public ViewXLogOnOutcome Outcome { get; }

        /// <summary>
        /// Сообщения, полученные от ViewX: причины отказа или предупреждения.
        /// </summary>
        public IReadOnlyList<string> Details { get; }

        /// <summary>
        /// Признак успешного входа хотя бы в одну систему.
        /// </summary>
        public bool Success => Outcome == ViewXLogOnOutcome.Success;
    }

    /// <summary>
    /// Итог операции выхода из ViewX.
    /// </summary>
    internal enum ViewXLogOffOutcome
    {
        /// <summary>Выход выполнен.</summary>
        Success,

        /// <summary>Активного сеанса нет: выходить не из чего.</summary>
        NotLoggedOn,

        /// <summary>Диалог подтверждения выхода ViewX не открылся.</summary>
        DialogNotOpened,

        /// <summary>ViewX сообщил об ошибке выхода.</summary>
        Failed,

        /// <summary>ViewX не завершил выход за отведённое время.</summary>
        TimedOut,

        /// <summary>Ошибка UI Automation.</summary>
        AutomationError
    }

    /// <summary>
    /// Результат операции выхода из ViewX.
    /// </summary>
    internal sealed class ViewXLogOffResult
    {
        /// <summary>
        /// Создаёт результат операции выхода.
        /// </summary>
        /// <param name="outcome">Итог операции.</param>
        /// <param name="details">Сообщения, полученные от ViewX.</param>
        public ViewXLogOffResult(ViewXLogOffOutcome outcome, IReadOnlyList<string>? details = null)
        {
            Outcome = outcome;
            Details = details ?? Array.Empty<string>();
        }

        /// <summary>
        /// Итог операции.
        /// </summary>
        public ViewXLogOffOutcome Outcome { get; }

        /// <summary>
        /// Сообщения, полученные от ViewX: причины отказа.
        /// </summary>
        public IReadOnlyList<string> Details { get; }

        /// <summary>
        /// Признак успешного выхода.
        /// </summary>
        public bool Success => Outcome == ViewXLogOffOutcome.Success;
    }

    /// <summary>
    /// Управляет клиентом ViewX / ClearSCADA через UI Automation: запуск приложения,
    /// вход в системы и выход из них выполняются так же, как это делает обычный пользователь.
    /// </summary>
    /// <remarks>
    /// COM-интерфейс ViewX (ViewX.Application) в этой версии не используется: класс
    /// ViewX.Application не зарегистрирован в системе, поэтому взаимодействие идёт
    /// через дерево UI Automation клиента ViewX.
    /// </remarks>
    internal static class ViewXAutomation
    {
        /// <summary>
        /// Имя процесса клиента ViewX.
        /// </summary>
        private const string ProcessName = "SE.Scada.ViewX";

        /// <summary>
        /// Имя исполняемого файла клиента ViewX.
        /// </summary>
        private const string ExecutableName = "SE.Scada.ViewX.exe";

        /// <summary>
        /// AutomationId главного окна ViewX.
        /// </summary>
        private const string MainWindowAutomationId = "mainWindow";

        /// <summary>
        /// AutomationId кнопки входа в панели состояния.
        /// </summary>
        private const string LogOnButtonAutomationId = "logOnButton";

        /// <summary>
        /// AutomationId кнопки выхода в панели состояния.
        /// </summary>
        private const string LogOffButtonAutomationId = "logOffButton";

        /// <summary>
        /// AutomationId элемента состояния входа в панели состояния.
        /// </summary>
        private const string LogOnStatusAutomationId = "AID_LogOnStatus";

        /// <summary>
        /// AutomationId кнопки входа на ленте (одиночный стиль).
        /// </summary>
        private const string RibbonLogOnSingleAutomationId = "AID_LogOn_SingleStyle";

        /// <summary>
        /// AutomationId кнопки входа на ленте (групповой стиль).
        /// </summary>
        private const string RibbonLogOnMultipleAutomationId = "AID_LogOn_MultipleStyle";

        /// <summary>
        /// AutomationId кнопки выхода на ленте (одиночный стиль).
        /// </summary>
        private const string RibbonLogOffSingleAutomationId = "AID_LogOff_SingleStyle";

        /// <summary>
        /// AutomationId кнопки выхода на ленте (групповой стиль).
        /// </summary>
        private const string RibbonLogOffMultipleAutomationId = "AID_LogOff_MultipleStyle";

        /// <summary>
        /// AutomationId пользовательского элемента диалога безопасности.
        /// </summary>
        private const string SecurityDialogContentAutomationId = "AID_SecurityDialogUserControl";

        /// <summary>
        /// AutomationId списка систем в диалоге входа.
        /// </summary>
        private const string SystemsComboAutomationId = "AID_LogOn_Systems";

        /// <summary>
        /// AutomationId поля имени пользователя.
        /// </summary>
        private const string UserNameAutomationId = "AID_LogOn_UserName";

        /// <summary>
        /// AutomationId поля пароля.
        /// </summary>
        private const string PasswordAutomationId = "AID_LogOn_Password";

        /// <summary>
        /// AutomationId кнопки подтверждения входа.
        /// </summary>
        private const string ConfirmLogOnAutomationId = "AID_LogOn_LogOn";

        /// <summary>
        /// AutomationId кнопки отмены диалога входа.
        /// </summary>
        private const string CancelAutomationId = "AID_LogOn_Cancel";

        /// <summary>
        /// AutomationId кнопки подтверждения выхода в диалоге безопасности ViewX.
        /// </summary>
        /// <remarks>
        /// Кнопка «Выход» в панели состояния только открывает диалог безопасности в режиме
        /// «Log Off»; сам выход выполняется этой кнопкой внутри диалога.
        /// </remarks>
        private const string DialogLogOffAutomationId = "AID_LogOn_LogOff";

        /// <summary>
        /// AutomationId кнопки подтверждения в диалоге ошибки входа.
        /// </summary>
        private const string ErrorOkAutomationId = "AID_LogOnError_Ok";

        /// <summary>
        /// AutomationId заголовка диалога ошибки входа.
        /// </summary>
        private const string ErrorTitleAutomationId = "AID_LogOnError_Title";

        /// <summary>
        /// AutomationId текстового элемента с именем системы внутри списка систем.
        /// </summary>
        private const string SystemNameAutomationId = "AID_SystemName";

        /// <summary>
        /// Текст пункта списка, соответствующего входу во все системы.
        /// </summary>
        private const string AllSystemsLabel = "All Systems";

        /// <summary>
        /// Интервал опроса состояния интерфейса ViewX.
        /// </summary>
        private const int PollIntervalMs = 300;

        /// <summary>
        /// Сколько времени ожидается появление главного окна после запуска ViewX.
        /// </summary>
        public static readonly TimeSpan ProcessStartTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Сколько времени ожидается появление диалога входа после нажатия кнопки.
        /// </summary>
        public static readonly TimeSpan DialogTimeout = TimeSpan.FromSeconds(20);

        /// <summary>
        /// Сколько времени ожидается ответ ViewX на попытку входа.
        /// </summary>
        public static readonly TimeSpan LogOnTimeout = TimeSpan.FromSeconds(150);

        /// <summary>
        /// Сколько времени ожидается завершение выхода из систем.
        /// </summary>
        public static readonly TimeSpan LogOffTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Проверяет, запущен ли клиент ViewX в текущем сеансе пользователя.
        /// </summary>
        /// <returns><c>true</c>, если процесс ViewX найден.</returns>
        public static bool IsRunning()
        {
            using Process? process = FindViewXProcess();
            return process is not null;
        }

        /// <summary>
        /// Выполняет вход в ViewX через диалог безопасности.
        /// </summary>
        /// <param name="systemSpec">Имя системы или <c>*</c> для входа во все системы.</param>
        /// <param name="knownSystems">Список систем из Systems.xml: помогает отличить пункт «все системы».</param>
        /// <param name="userName">Имя пользователя.</param>
        /// <param name="password">Пароль пользователя.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Результат операции входа.</returns>
        public static ViewXLogOnResult LogOn(
            string systemSpec,
            IReadOnlyCollection<string> knownSystems,
            string userName,
            string password,
            CancellationToken token)
        {
            try
            {
                AutomationElement? mainWindow = EnsureMainWindow(token);
                if (mainWindow is null)
                    return new ViewXLogOnResult(ViewXLogOnOutcome.ViewXNotFound);

                // Перед началом работы закрываем диалог, оставшийся от предыдущей попытки.
                CloseSecurityDialog(mainWindow);

                if (!OpenSecurityDialog(mainWindow, token, out AutomationElement? dialog) || dialog is null)
                    return new ViewXLogOnResult(ViewXLogOnOutcome.DialogNotOpened);

                // Если диалог успел перейти в состояние ошибки, возвращаем его к форме входа.
                if (FindByAutomationId(dialog, ErrorOkAutomationId) is AutomationElement errorOk)
                {
                    TryInvoke(errorOk);
                    dialog = WaitForSecurityDialog(mainWindow, TimeSpan.FromSeconds(10), token);
                    if (dialog is null)
                        return new ViewXLogOnResult(ViewXLogOnOutcome.DialogNotOpened);
                }

                // Определяем пункт списка, который соответствует запрошенной системе.
                IReadOnlyList<string> availableSystems = ReadSystemNames(dialog);
                string? targetLabel;
                if (systemSpec == "*")
                {
                    targetLabel = FindAllSystemsLabel(availableSystems, knownSystems);
                    if (targetLabel is null)
                    {
                        CloseSecurityDialog(mainWindow);
                        return new ViewXLogOnResult(ViewXLogOnOutcome.AllSystemsNotFound);
                    }
                }
                else
                {
                    targetLabel = availableSystems.FirstOrDefault(
                        name => string.Equals(name, systemSpec, StringComparison.OrdinalIgnoreCase));
                    if (targetLabel is null)
                    {
                        CloseSecurityDialog(mainWindow);
                        return new ViewXLogOnResult(ViewXLogOnOutcome.SystemNotFound);
                    }
                }

                if (!SelectSystem(dialog, targetLabel))
                {
                    CloseSecurityDialog(mainWindow);
                    return new ViewXLogOnResult(ViewXLogOnOutcome.SystemNotFound);
                }

                if (!FillField(dialog, UserNameAutomationId, userName) ||
                    !FillField(dialog, PasswordAutomationId, password))
                {
                    CloseSecurityDialog(mainWindow);
                    return new ViewXLogOnResult(
                        ViewXLogOnOutcome.AutomationError,
                        ["Не удалось заполнить поля диалога входа ViewX."]);
                }

                AutomationElement? confirmButton = WaitForLogOnButton(dialog, TimeSpan.FromSeconds(10), token);
                if (confirmButton is null || !TryInvoke(confirmButton))
                {
                    CloseSecurityDialog(mainWindow);
                    return new ViewXLogOnResult(
                        ViewXLogOnOutcome.AutomationError,
                        ["Кнопка входа ViewX осталась недоступной."]);
                }

                return WaitForLogOnResult(mainWindow, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is ElementNotAvailableException
                                               or InvalidOperationException
                                               or COMException
                                               or TimeoutException)
            {
                return new ViewXLogOnResult(ViewXLogOnOutcome.AutomationError, [exception.Message]);
            }
        }

        /// <summary>
        /// Выполняет выход из систем ViewX.
        /// </summary>
        /// <remarks>
        /// Кнопка выхода только открывает диалог безопасности ViewX в режиме «Log Off».
        /// Сам выход выполняется подтверждением внутри этого диалога, поэтому после нажатия
        /// кнопки в панели состояния нужно дождаться диалога и нажать в нём «Log Off».
        /// </remarks>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Результат операции выхода.</returns>
        public static ViewXLogOffResult LogOff(CancellationToken token)
        {
            try
            {
                AutomationElement? mainWindow = GetRunningMainWindow(TimeSpan.FromSeconds(10), token);
                if (mainWindow is null)
                    return new ViewXLogOffResult(ViewXLogOffOutcome.AutomationError, ["Окно ViewX не найдено."]);

                // Убираем диалог, оставшийся от предыдущей попытки, чтобы начать с чистого состояния.
                CloseSecurityDialog(mainWindow);

                // Кнопка выхода в панели состояния открывает диалог подтверждения выхода.
                bool invoked = InvokeLogOffButton(mainWindow);

                AutomationElement? dialog = WaitForSecurityDialog(mainWindow, TimeSpan.FromSeconds(15), token);

                // Диалог не появился: либо выходить не из чего, либо ViewX завершил выход сам.
                if (dialog is null)
                {
                    if (!invoked)
                        return new ViewXLogOffResult(ViewXLogOffOutcome.NotLoggedOn);

                    return WaitUntil(() => !IsLoggedOn(mainWindow), TimeSpan.FromSeconds(15), token)
                        ? new ViewXLogOffResult(ViewXLogOffOutcome.Success)
                        : new ViewXLogOffResult(ViewXLogOffOutcome.DialogNotOpened);
                }

                // Диалог мог открыться сразу с сообщением об ошибке.
                if (FindByAutomationId(dialog, ErrorOkAutomationId) is AutomationElement errorOk)
                {
                    List<string> details = ReadErrorDetails(dialog);
                    TryInvoke(errorOk);
                    Thread.Sleep(PollIntervalMs);
                    CloseSecurityDialog(mainWindow);
                    return new ViewXLogOffResult(ViewXLogOffOutcome.Failed, details);
                }

                // Подтверждаем выход кнопкой внутри диалога.
                AutomationElement? confirmButton = FindDialogLogOffButton(dialog);
                if (confirmButton is null || !TryInvoke(confirmButton))
                {
                    CloseSecurityDialog(mainWindow);
                    return new ViewXLogOffResult(
                        ViewXLogOffOutcome.DialogNotOpened,
                        ["Кнопка подтверждения выхода ViewX недоступна."]);
                }

                // Ждём, пока ViewX завершит выход и закроет диалог.
                if (!WaitForLogOffDialogToFinish(mainWindow, token))
                    return new ViewXLogOffResult(ViewXLogOffOutcome.Failed);

                // Убеждаемся, что сеанс действительно закрыт.
                bool loggedOff = WaitUntil(() => !IsLoggedOn(mainWindow), TimeSpan.FromSeconds(30), token);
                CloseSecurityDialog(mainWindow);

                return loggedOff
                    ? new ViewXLogOffResult(ViewXLogOffOutcome.Success)
                    : new ViewXLogOffResult(ViewXLogOffOutcome.TimedOut);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is ElementNotAvailableException
                                               or InvalidOperationException
                                               or COMException)
            {
                return new ViewXLogOffResult(ViewXLogOffOutcome.AutomationError, [exception.Message]);
            }
        }

        /// <summary>
        /// Ищет кнопку подтверждения выхода в диалоге безопасности ViewX.
        /// </summary>
        /// <param name="dialog">Диалог безопасности в режиме выхода.</param>
        /// <returns>Кнопка подтверждения или <c>null</c>.</returns>
        private static AutomationElement? FindDialogLogOffButton(AutomationElement dialog)
        {
            AutomationElement? button = FindByAutomationId(dialog, DialogLogOffAutomationId);
            if (button is not null)
                return button;

            // Резервный поиск по названию кнопки: в новых версиях ViewX идентификатор может измениться.
            foreach (string name in new[] { "Log Off", "Выход", "Выйти" })
            {
                AutomationElement? byName = dialog.FindFirst(
                    TreeScope.Descendants,
                    new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                        new PropertyCondition(AutomationElement.NameProperty, name)));

                if (byName is not null && SafeIsEnabled(byName))
                    return byName;
            }

            return null;
        }

        /// <summary>
        /// Ожидает, пока ViewX завершит выход и закроет диалог подтверждения.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns><c>true</c>, если выход завершён.</returns>
        private static bool WaitForLogOffDialogToFinish(AutomationElement mainWindow, CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + LogOffTimeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                AutomationElement? dialog = FindSecurityDialog(mainWindow);
                if (dialog is null)
                    return true;

                // ViewX сообщил, что выход не выполнен.
                if (FindByAutomationId(dialog, ErrorOkAutomationId) is AutomationElement errorOk)
                {
                    TryInvoke(errorOk);
                    Thread.Sleep(PollIntervalMs);
                    CloseSecurityDialog(mainWindow);
                    return false;
                }

                // Сеанс уже закрыт, но диалог ещё показывает итог — закрываем диалог.
                if (!IsLoggedOn(mainWindow))
                {
                    CloseSecurityDialog(mainWindow);
                    return true;
                }

                Thread.Sleep(PollIntervalMs);
            }

            CloseSecurityDialog(mainWindow);
            return false;
        }

        /// <summary>
        /// Закрывает главное окно ViewX, если приложение запущено.
        /// </summary>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns><c>true</c>, если окно закрыто или закрывать было нечего.</returns>
        public static bool CloseMainWindow(CancellationToken token)
        {
            try
            {
                using Process? process = FindViewXProcess();
                if (process is null)
                    return true;

                int processId = process.Id;
                AutomationElement? mainWindow = WaitForMainWindow(processId, TimeSpan.FromSeconds(5), token);
                if (mainWindow is null)
                    return false;

                if (!mainWindow.TryGetCurrentPattern(WindowPattern.Pattern, out object? patternObject) ||
                    patternObject is not WindowPattern windowPattern)
                {
                    return false;
                }

                windowPattern.Close();
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (exception is ElementNotAvailableException
                                               or InvalidOperationException
                                               or COMException)
            {
                return false;
            }
        }

        /// <summary>
        /// Определяет путь к исполняемому файлу ViewX.
        /// </summary>
        /// <param name="path">Найденный путь к SE.Scada.ViewX.exe.</param>
        /// <returns><c>true</c>, если файл найден.</returns>
        public static bool TryResolveExecutablePath(out string path)
        {
            path = string.Empty;

            // Запущенный экземпляр знает свой путь лучше всего.
            using (Process? running = FindViewXProcess())
            {
                if (running is not null)
                {
                    try
                    {
                        string? fileName = running.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(fileName) && File.Exists(fileName))
                        {
                            path = fileName;
                            return true;
                        }
                    }
                    catch (Exception exception) when (exception is InvalidOperationException
                                                       or System.ComponentModel.Win32Exception
                                                       or NotSupportedException)
                    {
                        // Доступ к модулю процесса может быть ограничен.
                    }
                }
            }

            // Каталог клиента, записанный установщиком ClearSCADA в реестр.
            foreach (string installLocation in ReadClientInstallLocations())
            {
                string candidate = Path.Combine(installLocation, ExecutableName);
                if (File.Exists(candidate))
                {
                    path = candidate;
                    return true;
                }
            }

            // Стандартные каталоги установки. Начиная с Geo SCADA Expert 2025
            // клиент ставится в каталог "ClearSCADA Client", в старых версиях — в "ClearSCADA".
            string?[] programFilesRoots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
            ];

            foreach (string? root in programFilesRoots)
            {
                if (string.IsNullOrEmpty(root))
                    continue;

                foreach (string folderName in new[] { "ClearSCADA Client", "ClearSCADA" })
                {
                    string candidate = Path.Combine(root, "Schneider Electric", folderName, ExecutableName);
                    if (File.Exists(candidate))
                    {
                        path = candidate;
                        return true;
                    }
                }
            }

            // Последний вариант: ищем самый новый клиент во всех каталогах Schneider Electric,
            // потому что имя каталога зависит от версии и установленных обновлений.
            string? newestExecutable = FindNewestClientExecutable(programFilesRoots);
            if (newestExecutable is not null)
            {
                path = newestExecutable;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Читает из реестра каталоги клиента ClearSCADA, записанные установщиком.
        /// </summary>
        /// <returns>Список существующих каталогов клиента.</returns>
        private static IEnumerable<string> ReadClientInstallLocations()
        {
            List<string> locations = [];

            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using RegistryKey? clearScadaKey = baseKey.OpenSubKey(@"SOFTWARE\Schneider Electric\ClearSCADA");
                    if (clearScadaKey is null)
                        continue;

                    foreach (string valueName in new[] { "InstallLocationClient", "InstallLocationClientx86", "InstallLocation" })
                    {
                        if (clearScadaKey.GetValue(valueName) is string location && !string.IsNullOrWhiteSpace(location))
                            locations.Add(location.Trim());
                    }
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException
                                                   or System.Security.SecurityException
                                                   or IOException)
                {
                    // Реестр недоступен — останутся стандартные каталоги.
                }
            }

            return locations
                .Where(location => !string.IsNullOrWhiteSpace(location) && Directory.Exists(location))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Ищет самый новый клиент ViewX среди каталогов установки Schneider Electric.
        /// </summary>
        /// <param name="programFilesRoots">Корневые каталоги Program Files.</param>
        /// <returns>Путь к SE.Scada.ViewX.exe или <c>null</c>.</returns>
        private static string? FindNewestClientExecutable(IEnumerable<string?> programFilesRoots)
        {
            string? newestPath = null;
            Version? newestVersion = null;

            foreach (string? root in programFilesRoots)
            {
                if (string.IsNullOrEmpty(root))
                    continue;

                string vendorFolder = Path.Combine(root, "Schneider Electric");
                if (!Directory.Exists(vendorFolder))
                    continue;

                List<string> candidates;
                try
                {
                    candidates = Directory.EnumerateDirectories(vendorFolder)
                        .Select(folder => Path.Combine(folder, ExecutableName))
                        .Where(File.Exists)
                        .ToList();
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                foreach (string candidate in candidates)
                {
                    Version? version = ReadFileVersion(candidate);

                    if (newestPath is null ||
                        (version is not null && (newestVersion is null || version > newestVersion)))
                    {
                        newestPath = candidate;
                        newestVersion = version ?? newestVersion;
                    }
                }
            }

            return newestPath;
        }

        /// <summary>
        /// Читает версию файла, не прерывая поиск при ошибке.
        /// </summary>
        /// <param name="filePath">Путь к файлу.</param>
        /// <returns>Версия файла или <c>null</c>.</returns>
        private static Version? ReadFileVersion(string filePath)
        {
            try
            {
                _ = Version.TryParse(FileVersionInfo.GetVersionInfo(filePath).FileVersion, out Version? version);
                return version;
            }
            catch (Exception exception) when (exception is FileNotFoundException
                                               or IOException
                                               or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Находит главное окно запущенного ViewX, при необходимости запускает приложение.
        /// </summary>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Элемент главного окна или <c>null</c>, если окно не появилось.</returns>
        private static AutomationElement? EnsureMainWindow(CancellationToken token)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                token.ThrowIfCancellationRequested();

                Process? process = FindViewXProcess();
                if (process is not null && process.HasExited)
                {
                    process.Dispose();
                    process = null;
                }

                if (process is null)
                {
                    process = StartViewXProcess();
                    if (process is null)
                        return null;
                }

                try
                {
                    AutomationElement? mainWindow = WaitForMainWindow(process.Id, ProcessStartTimeout, token);
                    if (mainWindow is not null)
                        return mainWindow;

                    // Если процесс завершился, пока мы ждали окно, пробуем запустить его ещё раз.
                    if (!HasExited(process))
                        return null;
                }
                finally
                {
                    process.Dispose();
                }
            }

            return null;
        }

        /// <summary>
        /// Находит главное окно уже запущенного ViewX без попыток запуска приложения.
        /// </summary>
        /// <param name="timeout">Максимальное время ожидания окна.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Элемент главного окна или <c>null</c>.</returns>
        private static AutomationElement? GetRunningMainWindow(TimeSpan timeout, CancellationToken token)
        {
            using Process? process = FindViewXProcess();
            if (process is null)
                return null;

            return WaitForMainWindow(process.Id, timeout, token);
        }

        /// <summary>
        /// Запускает клиент ViewX.
        /// </summary>
        /// <returns>Процесс ViewX или <c>null</c>, если запуск не удался.</returns>
        private static Process? StartViewXProcess()
        {
            if (!TryResolveExecutablePath(out string executablePath))
                return null;

            ProcessStartInfo startInfo = new(executablePath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty
            };

            try
            {
                return Process.Start(startInfo);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Ищет процесс ViewX, запущенный в текущем сеансе пользователя.
        /// </summary>
        /// <returns>Процесс ViewX или <c>null</c>.</returns>
        private static Process? FindViewXProcess()
        {
            int sessionId = Process.GetCurrentProcess().SessionId;

            foreach (Process process in Process.GetProcessesByName(ProcessName))
            {
                try
                {
                    if (process.SessionId == sessionId)
                        return process;
                }
                catch (InvalidOperationException)
                {
                    // Процесс мог завершиться во время проверки.
                }

                process.Dispose();
            }

            return null;
        }

        /// <summary>
        /// Ждёт появления главного окна ViewX с готовым интерфейсом.
        /// </summary>
        /// <param name="processId">Идентификатор процесса ViewX.</param>
        /// <param name="timeout">Максимальное время ожидания.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Элемент главного окна или <c>null</c>.</returns>
        private static AutomationElement? WaitForMainWindow(int processId, TimeSpan timeout, CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                AutomationElement? window = FindTopLevelWindow(processId, MainWindowAutomationId);

                // Интерфейс считается готовым, когда появилась панель состояния входа.
                if (window is not null && FindByAutomationId(window, LogOnStatusAutomationId) is not null)
                    return window;

                if (!ProcessExists(processId))
                    return null;

                Thread.Sleep(PollIntervalMs);
            }

            return null;
        }

        /// <summary>
        /// Ищет окно верхнего уровня процесса по AutomationId.
        /// </summary>
        /// <param name="processId">Идентификатор процесса.</param>
        /// <param name="automationId">Искомый AutomationId окна.</param>
        /// <returns>Найденное окно или <c>null</c>.</returns>
        private static AutomationElement? FindTopLevelWindow(int processId, string automationId)
        {
            foreach (AutomationElement window in GetTopLevelWindows(processId))
            {
                if (string.Equals(SafeAutomationId(window), automationId, StringComparison.Ordinal))
                    return window;
            }

            return null;
        }

        /// <summary>
        /// Возвращает окна верхнего уровня указанного процесса.
        /// </summary>
        /// <param name="processId">Идентификатор процесса.</param>
        /// <returns>Перечисление окон верхнего уровня.</returns>
        private static IEnumerable<AutomationElement> GetTopLevelWindows(int processId)
        {
            AutomationElementCollection windows = AutomationElement.RootElement.FindAll(
                TreeScope.Children,
                Condition.TrueCondition);

            foreach (AutomationElement window in windows)
            {
                int windowProcessId;
                try
                {
                    windowProcessId = (int)window.GetCurrentPropertyValue(AutomationElement.ProcessIdProperty);
                }
                catch (ElementNotAvailableException)
                {
                    continue;
                }

                if (windowProcessId == processId)
                    yield return window;
            }
        }

        /// <summary>
        /// Открывает диалог входа ViewX.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <param name="dialog">Найденный диалог входа.</param>
        /// <returns><c>true</c>, если диалог доступен.</returns>
        private static bool OpenSecurityDialog(
            AutomationElement mainWindow,
            CancellationToken token,
            out AutomationElement? dialog)
        {
            dialog = FindSecurityDialog(mainWindow);
            if (dialog is not null)
                return true;

            AutomationElement? logOnButton = FindByAutomationId(mainWindow, LogOnButtonAutomationId);
            if (logOnButton is null || !TryInvoke(logOnButton))
            {
                // Резервный путь: кнопка входа на ленте.
                AutomationElement? ribbonButton = FindByAutomationId(mainWindow, RibbonLogOnSingleAutomationId);
                if (ribbonButton is null || !SafeIsEnabled(ribbonButton))
                    ribbonButton = FindByAutomationId(mainWindow, RibbonLogOnMultipleAutomationId);

                if (ribbonButton is null || !TryInvoke(ribbonButton))
                    return false;
            }

            dialog = WaitForSecurityDialog(mainWindow, DialogTimeout, token);
            return dialog is not null;
        }

        /// <summary>
        /// Ожидает появления диалога входа ViewX.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <param name="timeout">Максимальное время ожидания.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Элемент диалога или <c>null</c>.</returns>
        private static AutomationElement? WaitForSecurityDialog(
            AutomationElement mainWindow,
            TimeSpan timeout,
            CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                AutomationElement? dialog = FindSecurityDialog(mainWindow);
                if (dialog is not null)
                    return dialog;

                Thread.Sleep(PollIntervalMs);
            }

            return null;
        }

        /// <summary>
        /// Находит открытый диалог безопасности ViewX.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <returns>Элемент диалога или <c>null</c>, если диалог закрыт.</returns>
        private static AutomationElement? FindSecurityDialog(AutomationElement mainWindow)
        {
            // ViewX показывает модальный диалог как вложенное окно внутри главного.
            AutomationElement? nested = mainWindow.FindFirst(
                TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));

            if (nested is not null && FindByAutomationId(nested, SecurityDialogContentAutomationId) is not null)
                return nested;

            // На случай отдельного окна: ищем окно процесса с содержимым диалога.
            int processId;
            try
            {
                processId = mainWindow.Current.ProcessId;
            }
            catch (ElementNotAvailableException)
            {
                return null;
            }

            foreach (AutomationElement window in GetTopLevelWindows(processId))
            {
                if (FindByAutomationId(window, SecurityDialogContentAutomationId) is not null)
                    return window;
            }

            return null;
        }

        /// <summary>
        /// Закрывает диалог безопасности ViewX, если он открыт.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        private static void CloseSecurityDialog(AutomationElement mainWindow)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                AutomationElement? dialog = FindSecurityDialog(mainWindow);
                if (dialog is null)
                    return;

                if (FindByAutomationId(dialog, ErrorOkAutomationId) is AutomationElement okButton && TryInvoke(okButton))
                {
                    Thread.Sleep(PollIntervalMs);
                    continue;
                }

                if (FindByAutomationId(dialog, CancelAutomationId) is AutomationElement cancelButton && TryInvoke(cancelButton))
                {
                    Thread.Sleep(PollIntervalMs);
                    continue;
                }

                // Кнопок не нашли — закрываем окно диалога напрямую, чтобы не оставить модальное окно.
                CloseDialogWindow(dialog);
                Thread.Sleep(PollIntervalMs);
                return;
            }
        }

        /// <summary>
        /// Закрывает окно модального диалога ViewX напрямую, без нажатия кнопок.
        /// </summary>
        /// <param name="dialog">Окно диалога.</param>
        private static void CloseDialogWindow(AutomationElement dialog)
        {
            try
            {
                if (dialog.TryGetCurrentPattern(WindowPattern.Pattern, out object? patternObject) &&
                    patternObject is WindowPattern windowPattern)
                {
                    windowPattern.Close();
                }
            }
            catch (Exception exception) when (exception is ElementNotAvailableException
                                               or InvalidOperationException
                                               or COMException)
            {
                // Диалог уже закрыт или недоступен.
            }
        }

        /// <summary>
        /// Читает список систем, доступных в диалоге входа.
        /// </summary>
        /// <param name="dialog">Диалог входа ViewX.</param>
        /// <returns>Названия пунктов списка систем.</returns>
        private static IReadOnlyList<string> ReadSystemNames(AutomationElement dialog)
        {
            List<string> names = [];
            AutomationElement? combo = FindByAutomationId(dialog, SystemsComboAutomationId);
            if (combo is null)
                return names;

            if (!combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object? patternObject) ||
                patternObject is not ExpandCollapsePattern expandPattern)
            {
                return names;
            }

            bool wasCollapsed = expandPattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed;
            if (wasCollapsed)
                expandPattern.Expand();

            try
            {
                AutomationElementCollection items = combo.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));

                foreach (AutomationElement item in items)
                {
                    string? name = GetSystemName(item);
                    if (!string.IsNullOrWhiteSpace(name))
                        names.Add(name);
                }
            }
            finally
            {
                if (wasCollapsed)
                    CollapseQuietly(expandPattern);
            }

            return names;
        }

        /// <summary>
        /// Выбирает систему в списке диалога входа.
        /// </summary>
        /// <param name="dialog">Диалог входа ViewX.</param>
        /// <param name="systemName">Название системы в списке.</param>
        /// <returns><c>true</c>, если система выбрана.</returns>
        private static bool SelectSystem(AutomationElement dialog, string systemName)
        {
            AutomationElement? combo = FindByAutomationId(dialog, SystemsComboAutomationId);
            if (combo is null)
                return false;

            if (!combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out object? patternObject) ||
                patternObject is not ExpandCollapsePattern expandPattern)
            {
                return false;
            }

            bool wasCollapsed = expandPattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed;
            if (wasCollapsed)
                expandPattern.Expand();

            try
            {
                AutomationElementCollection items = combo.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));

                foreach (AutomationElement item in items)
                {
                    string? name = GetSystemName(item);
                    if (name is null || !string.Equals(name, systemName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (!item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object? selectionObject) ||
                        selectionObject is not SelectionItemPattern selectionPattern)
                    {
                        return false;
                    }

                    selectionPattern.Select();
                    return selectionPattern.Current.IsSelected;
                }
            }
            finally
            {
                if (wasCollapsed)
                    CollapseQuietly(expandPattern);
            }

            return false;
        }

        /// <summary>
        /// Возвращает название системы из пункта списка.
        /// </summary>
        /// <param name="item">Пункт списка систем.</param>
        /// <returns>Название системы или <c>null</c>.</returns>
        private static string? GetSystemName(AutomationElement item)
        {
            AutomationElement? nameText = FindByAutomationId(item, SystemNameAutomationId);
            if (nameText is null)
                return null;

            string? name = nameText.Current.Name;
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }

        /// <summary>
        /// Определяет название пункта списка, соответствующего входу во все системы.
        /// </summary>
        /// <param name="availableSystems">Пункты списка систем ViewX.</param>
        /// <param name="knownSystems">Системы из Systems.xml.</param>
        /// <returns>Название пункта или <c>null</c>, если пункт не найден.</returns>
        private static string? FindAllSystemsLabel(
            IReadOnlyList<string> availableSystems,
            IReadOnlyCollection<string> knownSystems)
        {
            string? exactMatch = availableSystems.FirstOrDefault(
                name => string.Equals(name, AllSystemsLabel, StringComparison.OrdinalIgnoreCase));

            if (exactMatch is not null)
                return exactMatch;

            // Резервный вариант для локализованного интерфейса ViewX:
            // пункт «все системы» — единственный, которого нет в Systems.xml.
            HashSet<string> known = new(knownSystems, StringComparer.OrdinalIgnoreCase);
            List<string> unknown = availableSystems.Where(name => !known.Contains(name)).ToList();

            return unknown.Count == 1 ? unknown[0] : null;
        }

        /// <summary>
        /// Заполняет текстовое поле диалога входа.
        /// </summary>
        /// <param name="dialog">Диалог входа ViewX.</param>
        /// <param name="automationId">AutomationId поля.</param>
        /// <param name="value">Значение поля.</param>
        /// <returns><c>true</c>, если значение установлено.</returns>
        private static bool FillField(AutomationElement dialog, string automationId, string value)
        {
            AutomationElement? field = FindByAutomationId(dialog, automationId);
            if (field is null)
                return false;

            if (!field.TryGetCurrentPattern(ValuePattern.Pattern, out object? patternObject) ||
                patternObject is not ValuePattern valuePattern)
            {
                return false;
            }

            valuePattern.SetValue(value);
            return true;
        }

        /// <summary>
        /// Ожидает, пока кнопка входа станет доступной.
        /// </summary>
        /// <param name="dialog">Диалог входа ViewX.</param>
        /// <param name="timeout">Максимальное время ожидания.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Кнопка входа или <c>null</c>.</returns>
        private static AutomationElement? WaitForLogOnButton(
            AutomationElement dialog,
            TimeSpan timeout,
            CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                AutomationElement? button = FindByAutomationId(dialog, ConfirmLogOnAutomationId);
                if (button is not null && SafeIsEnabled(button))
                    return button;

                Thread.Sleep(PollIntervalMs);
            }

            return null;
        }

        /// <summary>
        /// Ожидает результат попытки входа.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns>Результат операции входа.</returns>
        private static ViewXLogOnResult WaitForLogOnResult(AutomationElement mainWindow, CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + LogOnTimeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                AutomationElement? dialog = FindSecurityDialog(mainWindow);

                // Диалог закрылся — ViewX завершил вход.
                if (dialog is null)
                    return new ViewXLogOnResult(ViewXLogOnOutcome.Success);

                AutomationElement? okButton = FindByAutomationId(dialog, ErrorOkAutomationId);
                if (okButton is not null)
                {
                    List<string> details = ReadErrorDetails(dialog);
                    TryInvoke(okButton);
                    Thread.Sleep(PollIntervalMs);

                    // Частичный успех: ViewX вошёл хотя бы в одну систему, но сообщил об ошибках.
                    bool loggedOn = IsLoggedOn(mainWindow);
                    CloseSecurityDialog(mainWindow);

                    return loggedOn
                        ? new ViewXLogOnResult(ViewXLogOnOutcome.Success, details)
                        : new ViewXLogOnResult(ViewXLogOnOutcome.Failure, details);
                }

                Thread.Sleep(PollIntervalMs);
            }

            CloseSecurityDialog(mainWindow);
            return new ViewXLogOnResult(ViewXLogOnOutcome.TimedOut);
        }

        /// <summary>
        /// Читает сообщения из диалога ошибки входа ViewX.
        /// </summary>
        /// <param name="dialog">Диалог ошибки входа.</param>
        /// <returns>Список сообщений вида «система: причина».</returns>
        private static List<string> ReadErrorDetails(AutomationElement dialog)
        {
            List<string> details = [];

            try
            {
                AutomationElementCollection items = dialog.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));

                foreach (AutomationElement item in items)
                {
                    List<string> parts = [];
                    AutomationElementCollection texts = item.FindAll(
                        TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));

                    foreach (AutomationElement text in texts)
                    {
                        string? value = text.Current.Name;
                        if (!string.IsNullOrWhiteSpace(value))
                            parts.Add(value.Trim());
                    }

                    if (parts.Count > 0)
                        details.Add(string.Join(": ", parts));
                }

                if (details.Count == 0)
                {
                    AutomationElement? title = FindByAutomationId(dialog, ErrorTitleAutomationId);
                    if (title is not null && !string.IsNullOrWhiteSpace(title.Current.Name))
                        details.Add(title.Current.Name.Trim());
                }
            }
            catch (ElementNotAvailableException)
            {
                // Диалог мог закрыться во время чтения.
            }
            catch (InvalidOperationException)
            {
                // Диалог мог закрыться во время чтения.
            }

            return details;
        }

        /// <summary>
        /// Проверяет, выполнен ли вход хотя бы в одну систему.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <returns><c>true</c>, если вход выполнен.</returns>
        private static bool IsLoggedOn(AutomationElement mainWindow)
        {
            // Доступная кнопка выхода — надёжный признак активного сеанса,
            // не зависящий от языка интерфейса ViewX.
            foreach (string automationId in new[]
                     {
                         LogOffButtonAutomationId,
                         RibbonLogOffSingleAutomationId,
                         RibbonLogOffMultipleAutomationId
                     })
            {
                if (FindByAutomationId(mainWindow, automationId) is AutomationElement control && SafeIsEnabled(control))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Нажимает кнопку выхода в панели состояния ViewX.
        /// </summary>
        /// <param name="mainWindow">Главное окно ViewX.</param>
        /// <returns><c>true</c>, если кнопка найдена и нажата.</returns>
        private static bool InvokeLogOffButton(AutomationElement mainWindow)
        {
            AutomationElement? logOffButton = FindByAutomationId(mainWindow, LogOffButtonAutomationId);
            if (logOffButton is not null && TryInvoke(logOffButton))
                return true;

            AutomationElement? ribbonButton = FindByAutomationId(mainWindow, RibbonLogOffSingleAutomationId);
            if (ribbonButton is null || !SafeIsEnabled(ribbonButton))
                ribbonButton = FindByAutomationId(mainWindow, RibbonLogOffMultipleAutomationId);

            return ribbonButton is not null && TryInvoke(ribbonButton);
        }

        /// <summary>
        /// Ищет элемент по AutomationId среди потомков указанного элемента.
        /// </summary>
        /// <param name="root">Корневой элемент поиска.</param>
        /// <param name="automationId">Искомый AutomationId.</param>
        /// <returns>Найденный элемент или <c>null</c>.</returns>
        private static AutomationElement? FindByAutomationId(AutomationElement root, string automationId)
        {
            try
            {
                return root.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
            }
            catch (ElementNotAvailableException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>
        /// Выполняет действие, связанное с элементом, если он доступен.
        /// </summary>
        /// <param name="element">Элемент с шаблоном Invoke.</param>
        /// <returns><c>true</c>, если действие выполнено.</returns>
        private static bool TryInvoke(AutomationElement element)
        {
            try
            {
                if (!element.Current.IsEnabled)
                    return false;

                if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out object? patternObject) ||
                    patternObject is not InvokePattern invokePattern)
                {
                    return false;
                }

                invokePattern.Invoke();
                return true;
            }
            catch (Exception exception) when (exception is ElementNotAvailableException
                                               or ElementNotEnabledException
                                               or InvalidOperationException
                                               or COMException)
            {
                return false;
            }
        }

        /// <summary>
        /// Проверяет, доступен ли элемент для действий пользователя.
        /// </summary>
        /// <param name="element">Проверяемый элемент.</param>
        /// <returns><c>true</c>, если элемент включён.</returns>
        private static bool SafeIsEnabled(AutomationElement element)
        {
            try
            {
                return element.Current.IsEnabled;
            }
            catch (ElementNotAvailableException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Возвращает AutomationId элемента без исключений.
        /// </summary>
        /// <param name="element">Проверяемый элемент.</param>
        /// <returns>AutomationId или пустая строка.</returns>
        private static string SafeAutomationId(AutomationElement element)
        {
            try
            {
                return element.Current.AutomationId ?? string.Empty;
            }
            catch (ElementNotAvailableException)
            {
                return string.Empty;
            }
            catch (InvalidOperationException)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// Сворачивает список систем, не прерывая основной сценарий при ошибке.
        /// </summary>
        /// <param name="expandPattern">Шаблон раскрытия списка.</param>
        private static void CollapseQuietly(ExpandCollapsePattern expandPattern)
        {
            try
            {
                expandPattern.Collapse();
            }
            catch (ElementNotAvailableException)
            {
                // Список мог быть уже закрыт или перестроен.
            }
            catch (InvalidOperationException)
            {
                // Список мог быть уже закрыт или перестроен.
            }
        }

        /// <summary>
        /// Ожидает выполнения условия.
        /// </summary>
        /// <param name="condition">Проверяемое условие.</param>
        /// <param name="timeout">Максимальное время ожидания.</param>
        /// <param name="token">Токен отмены операции.</param>
        /// <returns><c>true</c>, если условие выполнено.</returns>
        private static bool WaitUntil(Func<bool> condition, TimeSpan timeout, CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();

                if (condition())
                    return true;

                Thread.Sleep(PollIntervalMs);
            }

            return false;
        }

        /// <summary>
        /// Проверяет, что процесс с указанным идентификатором ещё выполняется.
        /// </summary>
        /// <param name="processId">Идентификатор процесса.</param>
        /// <returns><c>true</c>, если процесс выполняется.</returns>
        private static bool ProcessExists(int processId)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        /// <summary>
        /// Проверяет завершение процесса без исключений.
        /// </summary>
        /// <param name="process">Проверяемый процесс.</param>
        /// <returns><c>true</c>, если процесс завершён.</returns>
        private static bool HasExited(Process process)
        {
            try
            {
                return process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }
}
