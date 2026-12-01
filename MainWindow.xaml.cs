using Microsoft.Win32;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Xml.Linq;

namespace VX_Launcher
{
    /// <summary>
    /// Главное окно приложения, содержащее поля ввода учётных данных и запуск авторизации.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// Имя процесса ViewX, за завершением которого мы можем следить.
        /// </summary>
        private const string ViewXProcessName = "SE.Scada.ViewX";

        /// <summary>
        /// Значение задержки перед повторным запуском ViewX по умолчанию, в секундах.
        /// </summary>
        private const int DefaultRestartDelaySeconds = 10;

        /// <summary>
        /// Значение задержки перед автоматическим выходом по умолчанию, в минутах.
        /// </summary>
        private const int DefaultExitDelayMinutes = 120;

        /// <summary>
        /// HWND для помещения окна выше других в Z-order.
        /// </summary>
        private static readonly IntPtr HWND_TOP = new IntPtr(0);

        /// <summary>
        /// Сообщение WM_CLOSE.
        /// </summary>
        private const int WM_CLOSE = 0x0010;

        /// <summary>
        /// Флаг SetWindowPos: не менять размер окна.
        /// </summary>
        private const int SWP_NOSIZE = 0x0001;

        /// <summary>
        /// Флаг SetWindowPos: не менять позицию окна.
        /// </summary>
        private const int SWP_NOMOVE = 0x0002;

        /// <summary>
        /// Флаг SetWindowPos: показать окно, если оно скрыто.
        /// </summary>
        private const int SWP_SHOWWINDOW = 0x0040;

        /// <summary>
        /// Команда ShowWindow для восстановления окна.
        /// </summary>
        private const int SW_RESTORE = 9;

        /// <summary>
        /// Путь к INI-файлу рядом с исполняемым файлом.
        /// Используется для сохранения ранее введённых значений.
        /// </summary>
        private static readonly string IniPath = System.IO.Path.ChangeExtension(
            Environment.ProcessPath ?? AppContext.BaseDirectory, ".ini");

        /// <summary>
        /// Путь к системному XML-файлу ClearSCADA, из которого читается список доступных систем.
        /// </summary>
        private static readonly string SystemsXmlPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Schneider Electric",
            "ClearSCADA",
            "Systems.xml");

        /// <summary>
        /// Источник отмены для фонового ожидания завершения процесса.
        /// </summary>
        private CancellationTokenSource? _attachMonitorCts;

        /// <summary>
        /// Источник отмены для автоматического выхода по неактивности.
        /// </summary>
        private CancellationTokenSource? _exitAfterCts;

        /// <summary>
        /// Источник отмены для текущей операции входа или выхода через UI Automation.
        /// </summary>
        private CancellationTokenSource? _operationCts;

        /// <summary>
        /// Признак выполнения длительной операции: повторный запуск в это время не начинается.
        /// </summary>
        private bool _isBusy;

        /// <summary>
        /// Признак использования русского интерфейса.
        /// </summary>
        private readonly bool _isRussianUi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Базовый размер шрифта поля ошибок для последующего восстановления.
        /// </summary>
        private double _errorTextBaseFontSize;

        /// <summary>
        /// Создаёт главное окно и задаёт начальный фокус ввода после загрузки окна.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();

            ApplyLocalization();

            _errorTextBaseFontSize = TxtError.FontSize;

            TxtError.SizeChanged += (_, _) => RequestAdjustErrorTextFontSize();

            SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;

            // После отображения окна восстанавливаем сохранённые данные и выбираем
            // поле, которое должно быть готово к вводу без дополнительных действий пользователя.
            Loaded += (_, _) =>
            {
                bool loaded = LoadSettings();

                // Если данные были восстановлены, пользователь обычно продолжает ввод пароля.
                // Если данные не найдены, курсор сразу ставится в поле системы.
                if (loaded)
                    TxtPassword.Focus();
                else
                    TxtSystem.Focus();

                RequestAdjustErrorTextFontSize();
            };

            // При закрытии окна сохраняем актуальное состояние формы независимо от результата логина.
            Closing += (_, _) =>
            {
                SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;

                // Прерываем незавершённую операцию UI Automation, чтобы она не ждала ViewX.
                _operationCts?.Cancel();

                StopExitAfterMonitoring();
                StopAttachMonitoring();
                SaveSettings();
            };
        }

        /// <summary>
        /// Применяет локализацию к элементам интерфейса.
        /// </summary>
        private void ApplyLocalization()
        {
            Title = _isRussianUi ? "CS Launcher" : "CS Launcher";

            LblSystem.Content = _isRussianUi ? "Система:" : "System:";
            LblLogin.Content = _isRussianUi ? "Логин:" : "Login:";
            LblPassword.Content = _isRussianUi ? "Пароль:" : "Password:";

            BtnExit.Content = _isRussianUi ? "Выход" : "Exit";
            BtnLogOn.Content = _isRussianUi ? "Вход" : "LogOn";

            ChkAttachToProcess.Content = _isRussianUi ? "Перезапускать ViewX через" : "Restart ViewX after";
            TxtRestartUnit.Text = _isRussianUi ? "сек" : "sec";

            ChkExitAfter.Content = _isRussianUi ? "Выход после" : "Exit after";
            TxtExitUnit.Text = _isRussianUi ? "минут бездействия" : "minutes of inactivity";
        }

        /// <summary>
        /// Возвращает локализованную строку о необходимости заполнить логин.
        /// </summary>
        private string TextLoginRequired() => _isRussianUi
            ? "Заполните поле \"Логин\"."
            : "Please fill in the Login field.";

        /// <summary>
        /// Возвращает локализованную строку об отсутствии подходящих систем.
        /// </summary>
        private string TextNoSystemsFound() => _isRussianUi
            ? "Не найдены подходящие системы в Systems.xml."
            : "No matching systems were found in Systems.xml.";

        /// <summary>
        /// Возвращает локализованную строку о неудачном входе с причинами, полученными от ViewX.
        /// </summary>
        /// <param name="details">Сообщения, которые вернул ViewX.</param>
        private string TextLogonFailed(IReadOnlyList<string> details)
        {
            string prefix = _isRussianUi
                ? "Не удалось выполнить вход ни в одну систему."
                : "Failed to log on to any system.";

            return details.Count == 0 ? prefix : $"{prefix} {string.Join("; ", details)}";
        }

        /// <summary>
        /// Возвращает локализованную строку о неудачном выходе с причинами, полученными от ViewX.
        /// </summary>
        /// <param name="details">Сообщения, которые вернул ViewX.</param>
        private string TextLogoffFailed(IReadOnlyList<string> details)
        {
            string prefix = _isRussianUi
                ? "Не удалось выполнить выход ни из одной системы."
                : "Failed to log off from any system.";

            return details.Count == 0 ? prefix : $"{prefix} {string.Join("; ", details)}";
        }

        /// <summary>
        /// Возвращает локализованную строку о недоступном диалоге выхода ViewX.
        /// </summary>
        private string TextLogOffDialogFailed() => _isRussianUi
            ? "Не удалось открыть диалог выхода ViewX."
            : "The ViewX log off dialog could not be opened.";

        /// <summary>
        /// Возвращает локализованную строку о том, что ViewX не завершил выход вовремя.
        /// </summary>
        private string TextLogOffTimeout() => _isRussianUi
            ? "ViewX не завершил выход за отведённое время."
            : "ViewX did not finish logging off in time.";

        /// <summary>
        /// Возвращает локализованную строку о ненайденном клиенте ViewX.
        /// </summary>
        private string TextViewXNotFound() => _isRussianUi
            ? "Не удалось найти или запустить SE.Scada.ViewX.exe."
            : "SE.Scada.ViewX.exe could not be found or started.";

        /// <summary>
        /// Возвращает локализованную строку об отсутствии системы в списке ViewX.
        /// </summary>
        /// <param name="system">Запрошенное имя системы.</param>
        private string TextSystemNotListed(string system) => _isRussianUi
            ? $"Система \"{system}\" отсутствует в списке входа ViewX."
            : $"System \"{system}\" is not available in the ViewX logon list.";

        /// <summary>
        /// Возвращает локализованную строку об отсутствии пункта входа во все системы.
        /// </summary>
        private string TextAllSystemsNotFound() => _isRussianUi
            ? "В диалоге входа ViewX не найден пункт для входа во все системы."
            : "The ViewX logon dialog has no entry for logging on to all systems.";

        /// <summary>
        /// Возвращает локализованную строку о недоступном диалоге входа ViewX.
        /// </summary>
        private string TextLogOnDialogFailed() => _isRussianUi
            ? "Не удалось открыть диалог входа ViewX."
            : "The ViewX logon dialog could not be opened.";

        /// <summary>
        /// Возвращает локализованную строку об истечении времени ожидания ответа ViewX.
        /// </summary>
        private string TextLogOnTimeout() => _isRussianUi
            ? "ViewX не ответил за отведённое время."
            : "ViewX did not respond in time.";

        /// <summary>
        /// Возвращает локализованную строку об ошибке UI Automation.
        /// </summary>
        /// <param name="details">Подробности ошибки.</param>
        private string TextAutomationError(IReadOnlyList<string> details)
        {
            string prefix = _isRussianUi
                ? "Ошибка управления интерфейсом ViewX (UI Automation)."
                : "ViewX UI Automation error.";

            return details.Count == 0 ? prefix : $"{prefix} {string.Join("; ", details)}";
        }

        /// <summary>
        /// Возвращает локализованную строку о непредвиденной ошибке.
        /// </summary>
        /// <param name="message">Текст ошибки.</param>
        private string TextUnexpectedError(string message) => _isRussianUi
            ? $"Непредвиденная ошибка: {message}"
            : $"Unexpected error: {message}";

        /// <summary>
        /// Возвращает текст обратного отсчёта повторного запуска ViewX.
        /// </summary>
        private string TextRestartCountdown(int remaining) => _isRussianUi
            ? $"Перезапуск ViewX через {remaining} сек..."
            : $"Restart ViewX in {remaining} sec...";

        /// <summary>
        /// Загружает ранее сохранённые значения системы и логина из INI-файла.
        /// </summary>
        /// <returns>
        /// <c>true</c>, если оба значения успешно найдены и применены к полям ввода;
        /// иначе <c>false</c>.
        /// </returns>
        private bool LoadSettings()
        {
            // Если файл отсутствует, работать не с чем.
            if (!File.Exists(IniPath)) return false;

            // Читаем файл построчно и ищем нужные пары ключ=значение.
            var lines = File.ReadAllLines(IniPath);
            string? system = null, login = null, attachToProcess = null, restartDelaySeconds = null, exitAfter = null, exitDelayMinutes = null;

            foreach (var line in lines)
            {
                if (line.StartsWith("System=")) system = line["System=".Length..];
                else if (line.StartsWith("Login=")) login = line["Login=".Length..];
                else if (line.StartsWith("AttachToProcess=")) attachToProcess = line["AttachToProcess=".Length..];
                else if (line.StartsWith("RestartDelaySeconds=")) restartDelaySeconds = line["RestartDelaySeconds=".Length..];
                else if (line.StartsWith("ExitAfter=")) exitAfter = line["ExitAfter=".Length..];
                else if (line.StartsWith("ExitDelayMinutes=")) exitDelayMinutes = line["ExitDelayMinutes=".Length..];
            }

            // Для корректного восстановления нужны оба значения.
            if (string.IsNullOrEmpty(system) || string.IsNullOrEmpty(login)) return false;

            // Применяем сохранённые значения к полям формы.
            TxtSystem.Text = system;
            TxtLogin.Text = login;

            // Восстанавливаем значение задержки; при отсутствии или некорректном значении используем 10 секунд.
            TxtRestartDelaySeconds.Text = int.TryParse(restartDelaySeconds, out int delaySeconds) && delaySeconds >= 0
                ? delaySeconds.ToString()
                : DefaultRestartDelaySeconds.ToString();

            TxtExitDelayMinutes.Text = int.TryParse(exitDelayMinutes, out int exitMinutes) && exitMinutes > 0
                ? exitMinutes.ToString()
                : DefaultExitDelayMinutes.ToString();

            // Восстанавливаем состояние режима attach; если значение отсутствует,
            // считаем режим выключенным.
            ChkAttachToProcess.IsChecked = bool.TryParse(attachToProcess, out bool attachEnabled) && attachEnabled;

            ChkExitAfter.IsChecked = bool.TryParse(exitAfter, out bool exitEnabled) && exitEnabled;
            return true;
        }

        /// <summary>
        /// Сохраняет текущие значения системы и логина в INI-файл.
        /// </summary>
        private void SaveSettings()
        {
            // Считываем текущее значение системы из формы.
            string system = TxtSystem.Text.Trim();
            int restartDelaySeconds = GetRestartDelaySeconds(true);
            int exitDelayMinutes = GetExitDelayMinutes(true);

            // Если система сейчас пуста, сохраняем последнее значение из уже существующего файла,
            // чтобы не потерять ранее выбранную систему при обновлении только логина.
            if (string.IsNullOrWhiteSpace(system) && File.Exists(IniPath))
            {
                system = File.ReadLines(IniPath)
                    .FirstOrDefault(line => line.StartsWith("System="))?["System=".Length..] ?? string.Empty;
            }

            // Файл хранится в простом формате key=value, по одной паре на строку.
            File.WriteAllLines(IniPath, [
                $"System={system}",
                $"Login={TxtLogin.Text.Trim()}",
                $"AttachToProcess={ChkAttachToProcess.IsChecked == true}",
                $"RestartDelaySeconds={restartDelaySeconds}",
                $"ExitAfter={ChkExitAfter.IsChecked == true}",
                $"ExitDelayMinutes={exitDelayMinutes}"
            ]);
        }

        /// <summary>
        /// Читает ClearSCADA Systems.xml и возвращает список имён систем,
        /// удовлетворяющих требованиям по типу и видимости.
        /// </summary>
        /// <returns>Список значений атрибута <c>name</c> для подходящих систем.</returns>
        private static List<string> GetEligibleSystems()
        {
            // Если системный файл отсутствует, возвращаем пустой список без исключения.
            if (!File.Exists(SystemsXmlPath))
                return [];

            // Загружаем XML целиком, чтобы затем выбрать нужные элементы в дереве документа.
            XDocument document = XDocument.Load(SystemsXmlPath);

            // Отбираем только элементы System с ожидаемым набором атрибутов.
            return document
                .Descendants("System")
                .Where(system => (string?)system.Attribute("type") == "SCX"
                    && (string?)system.Attribute("enabled") == "true"
                    && (string?)system.Attribute("visibleInViewX") == "true")
                // Из отобранных узлов берём только имя системы.
                .Select(system => (string?)system.Attribute("name"))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!.Trim())
                .ToList();
        }

        /// <summary>
        /// Возвращает задержку повторного запуска ViewX в секундах.
        /// Некорректное значение заменяется на значение по умолчанию.
        /// </summary>
        /// <param name="normalizeText">Если <c>true</c>, обновляет поле ввода на корректное значение.</param>
        /// <returns>Неотрицательное количество секунд задержки.</returns>
        private int GetRestartDelaySeconds(bool normalizeText = false)
        {
            if (int.TryParse(TxtRestartDelaySeconds.Text.Trim(), out int delaySeconds) && delaySeconds >= 0)
                return delaySeconds;

            if (normalizeText)
                TxtRestartDelaySeconds.Text = DefaultRestartDelaySeconds.ToString();

            return DefaultRestartDelaySeconds;
        }

        /// <summary>
        /// Возвращает задержку автоматического выхода в минутах.
        /// Некорректное значение заменяется на значение по умолчанию.
        /// </summary>
        /// <param name="normalizeText">Если <c>true</c>, обновляет поле ввода на корректное значение.</param>
        /// <returns>Положительное количество минут задержки.</returns>
        private int GetExitDelayMinutes(bool normalizeText = false)
        {
            if (int.TryParse(TxtExitDelayMinutes.Text.Trim(), out int delayMinutes) && delayMinutes > 0)
                return delayMinutes;

            if (normalizeText)
                TxtExitDelayMinutes.Text = DefaultExitDelayMinutes.ToString();

            return DefaultExitDelayMinutes;
        }

        /// <summary>
        /// Обрабатывает нажатие Enter в обычных текстовых полях.
        /// Поведение эквивалентно нажатию Tab: фокус переходит на следующий элемент.
        /// </summary>
        /// <param name="sender">Текущий элемент ввода.</param>
        /// <param name="e">Аргументы клавиатурного события.</param>
        private void TxtField_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // Не даём системе обрабатывать Enter как обычный ввод символа.
                e.Handled = true;

                // Переводим фокус на следующий контрол в цепочке табуляции.
                ((UIElement)sender).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
        }

        /// <summary>
        /// Обрабатывает нажатие Enter в поле пароля и запускает процедуру авторизации.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Аргументы клавиатурного события.</param>
        private void TxtPassword_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                // Enter в пароле должен запускать тот же сценарий, что и кнопка «Пуск».
                e.Handled = true;
                BtnStart_Click(sender, e);
            }
        }

        /// <summary>
        /// Запускает вход через диалог ViewX: в одну систему или сразу во все системы.
        /// Если поле "Система" пустое, оно заменяется на символ <c>*</c>.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Аргументы события нажатия кнопки.</param>
        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            // Если был активен предыдущий attach-мониторинг, завершаем его,
            // чтобы новое ручное нажатие кнопки не создавало дублирующий цикл.
            StopAttachMonitoring();
            StopExitAfterMonitoring();

            // Стираем текст старой ошибки перед каждой новой попыткой входа.
            TxtError.Text = string.Empty;
            RequestAdjustErrorTextFontSize();

            // Читаем текущие значения полей формы.
            string system = TxtSystem.Text.Trim();
            string login = TxtLogin.Text.Trim();
            string password = TxtPassword.Password;

            // Пустое поле системы трактуем как запрос на вход во все системы.
            if (string.IsNullOrWhiteSpace(system))
            {
                system = "*";
                TxtSystem.Text = system;
            }

            // Сохраняем текущий снимок полей сразу, чтобы состояние чекбокса
            // и введённые значения не зависели от результата входа.
            SaveSettings();

            // Логин обязателен для любого режима авторизации.
            if (string.IsNullOrEmpty(login))
            {
                ShowError(TextLoginRequired());
                return;
            }

            // Список систем нужен, чтобы отличить пункт «все системы» в диалоге ViewX.
            List<string> knownSystems = GetEligibleSystems();
            if (system == "*" && knownSystems.Count == 0)
            {
                ShowError(TextNoSystemsFound());
                return;
            }

            SetBusy(true);
            using CancellationTokenSource operationCts = new();
            _operationCts = operationCts;

            try
            {
                // UI Automation управляет чужим интерфейсом, поэтому сценарий выполняется
                // в фоновом потоке: окно приложения остаётся отзывчивым на время подключения.
                ViewXLogOnResult result = await Task.Run(
                    () => ViewXAutomation.LogOn(system, knownSystems, login, password, operationCts.Token),
                    operationCts.Token);

                // Успех считается достигнутым при наличии хотя бы одного успешного входа.
                if (result.Success)
                {
                    // Поднимаем окно ViewX поверх остальных окон, чтобы можно было сразу приступить к работе.
                    BringViewXWindowToTop();

                    // Если пользователь включил режим attach, начинаем фоновое ожидание завершения ViewX.
                    if (ChkAttachToProcess.IsChecked == true)
                        StartAttachMonitoring();

                    return;
                }

                ShowError(DescribeLogOnFailure(result, system));
            }
            catch (OperationCanceledException)
            {
                // Операция прервана при закрытии приложения.
            }
            catch (Exception exception)
            {
                ShowError(TextUnexpectedError(exception.Message));
            }
            finally
            {
                _operationCts = null;
                SetBusy(false);
            }
        }

        /// <summary>
        /// Выполняет выход из систем ViewX и закрывает приложение.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Аргументы события нажатия кнопки.</param>
        private async void BtnLogOff_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
                return;

            // Выход должен прервать текущий сеанс отслеживания ViewX, но не менять состояние чекбокса.
            StopAttachMonitoring();
            StopExitAfterMonitoring();

            TxtError.Text = string.Empty;
            RequestAdjustErrorTextFontSize();

            // Сохраняем настройки кнопки Exit независимо от результата выхода.
            SaveSettings();

            // Если активного процесса ViewX нет, создавать новый экземпляр не требуется и выход невозможен.
            if (!ViewXAutomation.IsRunning())
            {
                ExitApplication();
                return;
            }

            SetBusy(true);
            using CancellationTokenSource operationCts = new();
            _operationCts = operationCts;

            try
            {
                ViewXLogOffResult logOffResult = await Task.Run(
                    () => ViewXAutomation.LogOff(operationCts.Token),
                    operationCts.Token);

                if (!logOffResult.Success)
                {
                    ShowError(DescribeLogOffFailure(logOffResult));
                    return;
                }

                // После успешного выхода закрываем ViewX и завершаем работу лаунчера.
                bool closed = await Task.Run(
                    () => ViewXAutomation.CloseMainWindow(operationCts.Token),
                    operationCts.Token);

                if (!closed)
                    CloseViewXWindow();

                Application.Current.Shutdown();
            }
            catch (OperationCanceledException)
            {
                // Операция прервана при закрытии приложения.
            }
            catch (Exception exception)
            {
                ShowError(TextUnexpectedError(exception.Message));
            }
            finally
            {
                _operationCts = null;
                SetBusy(false);
            }
        }

        /// <summary>
        /// Преобразует результат операции входа в текст для области сообщений.
        /// </summary>
        /// <param name="result">Результат операции входа.</param>
        /// <param name="system">Запрошенная система.</param>
        /// <returns>Текст сообщения об ошибке.</returns>
        private string DescribeLogOnFailure(ViewXLogOnResult result, string system) => result.Outcome switch
        {
            ViewXLogOnOutcome.ViewXNotFound => TextViewXNotFound(),
            ViewXLogOnOutcome.SystemNotFound => TextSystemNotListed(system),
            ViewXLogOnOutcome.AllSystemsNotFound => TextAllSystemsNotFound(),
            ViewXLogOnOutcome.DialogNotOpened => TextLogOnDialogFailed(),
            ViewXLogOnOutcome.TimedOut => TextLogOnTimeout(),
            ViewXLogOnOutcome.AutomationError => TextAutomationError(result.Details),
            _ => TextLogonFailed(result.Details)
        };

        /// <summary>
        /// Преобразует результат операции выхода в текст для области сообщений.
        /// </summary>
        /// <param name="result">Результат операции выхода.</param>
        /// <returns>Текст сообщения об ошибке.</returns>
        private string DescribeLogOffFailure(ViewXLogOffResult result) => result.Outcome switch
        {
            ViewXLogOffOutcome.DialogNotOpened => TextLogOffDialogFailed(),
            ViewXLogOffOutcome.TimedOut => TextLogOffTimeout(),
            ViewXLogOffOutcome.AutomationError => TextAutomationError(result.Details),
            _ => TextLogoffFailed(result.Details)
        };

        /// <summary>
        /// Блокирует кнопки на время выполнения длительной операции.
        /// </summary>
        /// <param name="busy">Признак выполнения операции.</param>
        private void SetBusy(bool busy)
        {
            _isBusy = busy;
            BtnLogOn.IsEnabled = !busy;
            BtnExit.IsEnabled = !busy;
        }

        /// <summary>
        /// Закрывает приложение без отображения ошибки.
        /// </summary>
        private void ExitApplication()
        {
            StopExitAfterMonitoring();
            StopAttachMonitoring();
            Application.Current.Shutdown();
        }

        /// <summary>
        /// Закрывает главное окно ViewX через WM_CLOSE.
        /// Используется как резервный путь, если UI Automation не смог закрыть окно.
        /// </summary>
        private void CloseViewXWindow()
        {
            Process? process = FindCurrentUserViewXProcess();
            if (process is null)
                return;

            IntPtr handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero)
                return;

            _ = PostMessage(handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>
        /// Останавливает текущее фоновое ожидание процесса ViewX, если оно было запущено.
        /// </summary>
        private void StopAttachMonitoring()
        {
            _attachMonitorCts?.Cancel();
            _attachMonitorCts?.Dispose();
            _attachMonitorCts = null;
        }

        /// <summary>
        /// Останавливает автоматический выход по неактивности.
        /// </summary>
        private void StopExitAfterMonitoring()
        {
            _exitAfterCts?.Cancel();
            _exitAfterCts?.Dispose();
            _exitAfterCts = null;
        }

        /// <summary>
        /// Показывает окно приложения и отображает сообщение об ошибке.
        /// </summary>
        /// <param name="message">Текст сообщения об ошибке.</param>
        private void ShowError(string message)
        {
            RestoreAndActivateWindow();

            TxtError.Text = message;
            AdjustErrorTextFontSize();
        }

        /// <summary>
        /// Восстанавливает окно приложения и пытается перевести его в foreground.
        /// </summary>
        private void RestoreAndActivateWindow()
        {
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;

            Show();
            Activate();

            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                _ = ShowWindow(handle, SW_RESTORE);
                _ = SetForegroundWindow(handle);
            }

            Topmost = true;
            Topmost = false;
        }

        /// <summary>
        /// Сворачивает окно приложения на задний план после успешного логина.
        /// </summary>
        private void MinimizeToBackground()
        {
            WindowState = WindowState.Minimized;
        }

        /// <summary>
        /// Перемещает окно ViewX на вершину Z-order после успешного логина.
        /// </summary>
        private void BringViewXWindowToTop()
        {
            Process? process = FindCurrentUserViewXProcess();
            if (process is null)
                return;

            IntPtr handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero)
                return;

            // SetWindowPos(HWND_TOP, ...) поднимает окно поверх остальных без изменения размера и позиции.
            _ = SetWindowPos(handle, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
        }

        /// <summary>
        /// Немедленно отключает мониторинг процесса при снятии чекбокса Attach to process.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Аргументы Routed-события.</param>
        private void ChkAttachToProcess_Unchecked(object sender, RoutedEventArgs e)
        {
            TxtError.Text = string.Empty;
            StopAttachMonitoring();
            RequestAdjustErrorTextFontSize();
        }

        /// <summary>
        /// Немедленно отключает автозавершение по неактивности при снятии чекбокса Exit after.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Аргументы Routed-события.</param>
        private void ChkExitAfter_Unchecked(object sender, RoutedEventArgs e)
        {
            StopExitAfterMonitoring();
        }

        /// <summary>
        /// Подгоняет размер шрифта сообщения об ошибке так, чтобы текст помещался в видимую область.
        /// </summary>
        private void AdjustErrorTextFontSize()
        {
            TxtError.FontSize = _errorTextBaseFontSize;
        }

        /// <summary>
        /// Запрашивает подгонку размера шрифта сообщения на следующем проходе UI-layout.
        /// </summary>
        private void RequestAdjustErrorTextFontSize()
        {
            AdjustErrorTextFontSize();
        }


        /// <summary>
        /// Обрабатывает события блокировки/разблокировки и подключения/отключения сеанса.
        /// </summary>
        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            _ = Dispatcher.BeginInvoke(() => HandleSessionSwitch(e.Reason));
        }

        /// <summary>
        /// Запускает или останавливает автозавершение по неактивности в зависимости от причины системного события.
        /// </summary>
        /// <param name="reason">Причина переключения сеанса.</param>
        private void HandleSessionSwitch(SessionSwitchReason reason)
        {
            if (reason is SessionSwitchReason.SessionLock or SessionSwitchReason.RemoteDisconnect)
            {
                StartExitAfterMonitoring();
            }
            else if (reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect)
            {
                StopExitAfterMonitoring();
            }
        }

        /// <summary>
        /// Запускает ожидание автоматического выхода по неактивности.
        /// </summary>
        private void StartExitAfterMonitoring()
        {
            if (ChkExitAfter.IsChecked != true)
                return;

            int exitDelayMinutes = GetExitDelayMinutes();
            if (exitDelayMinutes <= 0)
                return;

            StopExitAfterMonitoring();

            _exitAfterCts = new CancellationTokenSource();
            CancellationToken token = _exitAfterCts.Token;

            _ = Task.Run(() => MonitorExitAfterAsync(exitDelayMinutes, token), token);
        }

        /// <summary>
        /// Ожидает заданное количество минут и затем закрывает приложение, если ожидание не было отменено.
        /// </summary>
        /// <param name="delayMinutes">Задержка в минутах.</param>
        /// <param name="token">Токен отмены.</param>
        private async Task MonitorExitAfterAsync(int delayMinutes, CancellationToken token)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(delayMinutes), token).ConfigureAwait(false);

                if (token.IsCancellationRequested)
                    return;

                // По истечении времени выполняем тот же сценарий, что и при нажатии кнопки Exit.
                await Dispatcher.InvokeAsync(() => BtnLogOff_Click(this, new RoutedEventArgs()));
            }
            catch (OperationCanceledException)
            {
                // Отмена по unlock/reconnect или при закрытии приложения.
            }
        }

        /// <summary>
        /// Запускает фоновое ожидание завершения процесса ViewX и после его закрытия
        /// инициирует повторный логон с текущими настройками формы.
        /// </summary>
        private void StartAttachMonitoring()
        {
            StopAttachMonitoring();

            _attachMonitorCts = new CancellationTokenSource();
            CancellationToken token = _attachMonitorCts.Token;

            _ = Task.Run(() => MonitorViewXProcessAsync(token), token);
        }

        /// <summary>
        /// Ожидает появления и завершения процесса ViewX в фоновом потоке.
        /// </summary>
        /// <param name="token">Токен отмены, который прерывает ожидание при новом запуске авторизации.</param>
        private async Task MonitorViewXProcessAsync(CancellationToken token)
        {
            try
            {
                using Process? process = await WaitForViewXProcessAsync(token).ConfigureAwait(false);

                if (process is null)
                    return;

                // WaitForExit не требует повышения привилегий для процесса того же пользователя/сеанса.
                process.WaitForExit();

                if (token.IsCancellationRequested)
                    return;

                int restartDelaySeconds = await Dispatcher.InvokeAsync(() => GetRestartDelaySeconds());

                // Если задержка задана, показываем обратный отсчёт в области сообщений.
                if (restartDelaySeconds > 0)
                {
                    await RunRestartCountdownAsync(restartDelaySeconds, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                        return;
                }

                // Очищаем область сообщений и даём UI успеть отрисовать пустое состояние
                // до повторного запуска процесса логина.
                await Dispatcher.InvokeAsync(() =>
                {
                    TxtError.Text = string.Empty;
                    AdjustErrorTextFontSize();
                });
                await Task.Delay(100, token).ConfigureAwait(false);

                // После завершения отсчёта возвращаемся в UI-поток и повторяем логон.
                await Dispatcher.InvokeAsync(() => BtnStart_Click(this, new RoutedEventArgs()));
            }
            catch (OperationCanceledException)
            {
                // Нормальный сценарий при новом ручном запуске авторизации.
            }
            catch (InvalidOperationException)
            {
                // Процесс мог завершиться между поиском и началом ожидания.
            }
        }

        /// <summary>
        /// Отображает обратный отсчёт до повторного запуска ViewX.
        /// </summary>
        /// <param name="delaySeconds">Начальная задержка в секундах.</param>
        /// <param name="token">Токен отмены.</param>
        private async Task RunRestartCountdownAsync(int delaySeconds, CancellationToken token)
        {
            for (int remaining = delaySeconds; remaining > 0; remaining--)
            {
                token.ThrowIfCancellationRequested();

                int currentRemaining = remaining;
                await Dispatcher.InvokeAsync(() =>
                {
                    TxtError.Text = TextRestartCountdown(currentRemaining);
                    AdjustErrorTextFontSize();
                });
                await Task.Delay(1000, token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Ищет процесс ViewX, запущенный в текущем сеансе пользователя.
        /// Если процесс ещё не появился, продолжает ждать до отмены.
        /// </summary>
        /// <param name="token">Токен отмены ожидания.</param>
        /// <returns>Объект процесса или <c>null</c>, если ожидание было отменено.</returns>
        private static async Task<Process?> WaitForViewXProcessAsync(CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();

                Process? process = FindCurrentUserViewXProcess();
                if (process is not null)
                    return process;

                await Task.Delay(500, token).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Находит экземпляр процесса ViewX в текущем сеансе пользователя.
        /// </summary>
        /// <returns>Подходящий процесс или <c>null</c>, если процесс не найден.</returns>
        private static Process? FindCurrentUserViewXProcess()
        {
            int currentSessionId = Process.GetCurrentProcess().SessionId;

            foreach (Process process in Process.GetProcessesByName(ViewXProcessName))
            {
                try
                {
                    if (process.SessionId == currentSessionId)
                        return process;
                }
                catch (InvalidOperationException)
                {
                    // Процесс мог завершиться в момент проверки.
                }
            }

            return null;
        }

        /// <summary>
        /// Перемещает указанное окно в Z-order с помощью Win32 SetWindowPos.
        /// </summary>
        /// <param name="hWnd">Дескриптор окна.</param>
        /// <param name="hWndInsertAfter">Позиция в Z-order, например HWND_TOP.</param>
        /// <param name="x">Координата X (игнорируется при SWP_NOMOVE).</param>
        /// <param name="y">Координата Y (игнорируется при SWP_NOMOVE).</param>
        /// <param name="cx">Ширина (игнорируется при SWP_NOSIZE).</param>
        /// <param name="cy">Высота (игнорируется при SWP_NOSIZE).</param>
        /// <param name="uFlags">Комбинация флагов SetWindowPos.</param>
        /// <returns><c>true</c>, если операция выполнена успешно; иначе <c>false</c>.</returns>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int uFlags);

        /// <summary>
        /// Отправляет оконное сообщение.
        /// </summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// Восстанавливает окно из свёрнутого состояния.
        /// </summary>
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        /// <summary>
        /// Переводит окно в foreground.
        /// </summary>
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}
