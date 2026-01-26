using ServerApp.Models;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Timers;
using Timer = System.Timers.Timer;

namespace ServerApp.ViewModels
{
    public class MainViewModel :ViewModelBase
    {
        // ========== ПОЛЯ И СВОЙСТВА ==========
        private TcpListener _server;
        private CancellationTokenSource _cts;
        private ComputerInfo _selectedComputer;
        private string _connectionStatus = "Сервер не запущен";
        private Timer _autoRefreshTimer;

        // Коллекция подключенных компьютеров
        public ObservableCollection<ComputerInfo> Computers { get; } = new ObservableCollection<ComputerInfo>( );

        // Свойство для выбранного компьютера
        public ComputerInfo SelectedComputer
        {
            get => _selectedComputer;
            set => SetProperty(ref _selectedComputer, value);
        }

        // Статус подключения сервера
        public string ConnectionStatus
        {
            get => _connectionStatus;
            set => SetProperty(ref _connectionStatus, value);
        }

        // ========== КОМАНДЫ UI ==========
        public ICommand StartServerCommand { get; }
        public ICommand StopServerCommand { get; }
        public ICommand RefreshAllCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand KillProcessCommand { get; }
        public ICommand RebootCommand { get; }
        public ICommand ClearTempCommand { get; }

        // ========== КОНСТРУКТОР ==========
        public MainViewModel ()
        {
            // Инициализация команд
            StartServerCommand = new RelayCommand(StartServer, CanStartServer);
            StopServerCommand = new RelayCommand(StopServer, CanStopServer);
            RefreshAllCommand = new RelayCommand(RefreshAllMetrics);
            RefreshCommand = new RelayCommand(RefreshMetrics, CanControlComputer);
            KillProcessCommand = new RelayCommand<ProcessInfo>(KillProcess, CanKillProcess);
            RebootCommand = new RelayCommand(RebootComputer, CanControlComputer);
            ClearTempCommand = new RelayCommand(ClearTemp, CanControlComputer);

            InitializeAutoRefresh( );
        }

        // ========== УПРАВЛЕНИЕ СЕРВЕРОМ ==========

        /// <summary>
        /// Инициализация таймера для автообновления метрик (каждые 15 секунд)
        /// </summary>
        private void InitializeAutoRefresh ()
        {
            _autoRefreshTimer = new Timer(15000);
            _autoRefreshTimer.Elapsed += async (s, e) => await AutoRefreshMetrics( );
            _autoRefreshTimer.AutoReset = true;
        }

        /// <summary>
        /// Автоматическое обновление метрик всех подключенных компьютеров
        /// </summary>
        private async Task AutoRefreshMetrics ()
        {
            if (Computers.Count == 0) return;

            await Application.Current.Dispatcher.InvokeAsync(async () =>
            {
                foreach (var computer in Computers.Where(c => c.Status == "Подключен"))
                {
                    await RequestMetricsFromClient(computer);
                }
            });
        }

        /// <summary>
        /// Проверка возможности запуска сервера
        /// </summary>
        private bool CanStartServer () => _server == null || !_server.Server.IsBound;

        /// <summary>
        /// Проверка возможности остановки сервера
        /// </summary>
        private bool CanStopServer () => _server != null && _server.Server.IsBound;

        /// <summary>
        /// Проверка возможности управления выбранным компьютером
        /// </summary>
        private bool CanControlComputer () => SelectedComputer != null && SelectedComputer.Status == "Подключен";

        /// <summary>
        /// Проверка возможности завершения процесса на выбранном компьютере
        /// </summary>
        private bool CanKillProcess (ProcessInfo process) => process != null && SelectedComputer != null && SelectedComputer.Status == "Подключен";

        /// <summary>
        /// Запуск TCP сервера на порту 12345
        /// </summary>
        private async void StartServer ()
        {
            try
            {
                _cts = new CancellationTokenSource( );
                _server = new TcpListener(IPAddress.Any, 12345);
                _server.Start( );
                ConnectionStatus = "Сервер запущен на порту 12345";
                _autoRefreshTimer.Start( );

                // Асинхронный прием подключений клиентов
                _ = Task.Run(async () =>
                {
                    while (!_cts.Token.IsCancellationRequested)
                    {
                        try
                        {
                            var client = await _server.AcceptTcpClientAsync( );
                            _ = Task.Run(() => HandleClient(client));
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Ошибка при принятии подключения: {ex.Message}");
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Не удалось запустить сервер: {ex.Message}", "Ошибка",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                ConnectionStatus = "Ошибка запуска сервера";
            }
        }

        /// <summary>
        /// Остановка TCP сервера и очистка ресурсов
        /// </summary>
        public void StopServer ()
        {
            try
            {
                _autoRefreshTimer.Stop( );
                _cts?.Cancel( );
                _server?.Stop( );

                // Обновление статуса всех компьютеров
                foreach (var computer in Computers)
                {
                    computer.Status = "Отключен";
                }

                ConnectionStatus = "Сервер остановлен";
                MessageBox.Show("Сервер остановлен", "Информация",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при остановке сервера: {ex.Message}", "Ошибка",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ========== ОБРАБОТКА ПОДКЛЮЧЕНИЙ КЛИЕНТОВ ==========

        /// <summary>
        /// Обработка подключения клиента
        /// </summary>
        private async Task HandleClient (TcpClient client)
        {
            string clientIp = "Неизвестен";
            StreamWriter writer = null;
            ComputerInfo computer = null;

            try
            {
                var remoteEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
                clientIp = remoteEndPoint?.Address.ToString( ) ?? "Неизвестен";
                computer = new ComputerInfo
                {
                    IP = clientIp,
                    Name = $"ПК_{clientIp.Replace(".", "_")}",
                    Status = "Подключен",
                    LastUpdate = DateTime.Now,
                    Uptime = "0:00:00"
                };

                Application.Current.Dispatcher.Invoke(() =>
                {
                    Computers.Add(computer);
                });

                using (var stream = client.GetStream( ))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
                    computer.Writer = writer;
                    await SendEncryptedMessage(writer, "GET_METRICS");
                    while (client.Connected && !_cts.Token.IsCancellationRequested)
                    {
                        if (stream.DataAvailable)
                        {
                            var encryptedMessage = await reader.ReadLineAsync( );
                            if (!string.IsNullOrEmpty(encryptedMessage))
                            {
                                var message = DecryptMessage(encryptedMessage);
                                if (!string.IsNullOrEmpty(message))
                                {
                                    await ProcessClientMessage(message, computer);
                                }
                            }
                        }

                        await Task.Delay(1000);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка обработки клиента {clientIp}: {ex.Message}");
            }
            finally
            {
                // Очистка ресурсов при отключении клиента
                if (computer != null)
                {
                    computer.Status = "Отключен";
                    computer.CPU = 0;
                    computer.RAM = 0;
                    computer.ProcessCount = 0;
                    computer.Processes.Clear( );
                    computer.Writer = null;
                }

                writer?.Close( );
                client.Close( );
            }
        }

        // ========== ОБРАБОТКА СООБЩЕНИЙ ОТ КЛИЕНТОВ ==========

        /// <summary>
        /// Обработка входящих сообщений от клиента
        /// </summary>
        private async Task ProcessClientMessage (string message, ComputerInfo computer)
        {
            // Удаление BOM символов
            message = message.TrimStart('\uFEFF', '\u200B', '\uFFFE');
            if (message.StartsWith("METRICS:"))
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        var metricsJson = message.Substring(8);
                        var metrics = JsonSerializer.Deserialize<SystemMetrics>(metricsJson);
                        computer.CPU = metrics.CPU;
                        computer.RAM = metrics.RAM;
                        computer.ProcessCount = metrics.ProcessCount;
                        computer.LastUpdate = DateTime.Now;
                        computer.Processes.Clear( );
                        foreach (var process in metrics.Processes.OrderByDescending(p => p.MemoryMB))
                        {
                            computer.Processes.Add(process);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Ошибка десериализации метрик: {ex.Message}");
                    }
                });
            }
            else if (message == "HELP_REQUEST")
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var result = MessageBox.Show(
                        $"Запрос на помощь от пользователя!\n\n" +
                        $"Компьютер: {computer.Name}\n" +
                        $"IP: {computer.IP}\n" +
                        $"Время: {DateTime.Now:HH:mm:ss}\n\n" +
                        $"Что делаем?",
                        "СРОЧНО: Запрос на помощь",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Warning,
                        MessageBoxResult.Yes);

                    if (result == MessageBoxResult.Yes)
                    {
                        SelectedComputer = computer;
                        ShowNotification("Запрос помощи",
                            $"Подключено к {computer.Name} для оказания помощи");
                    }
                });
            }
            else if (message.StartsWith("CLIENT_INFO:"))
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    try
                    {
                        var infoJson = message.Substring(12);
                        var info = JsonSerializer.Deserialize<dynamic>(infoJson);
                        computer.Name = $"{info.MachineName} ({Environment.UserName})";
                        computer.AdditionalInfo = info.AdditionalInfo;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Ошибка десериализации информации о клиенте: {ex.Message}");
                    }
                });
            }
            else if (message.StartsWith("CMD_RESULT:"))
            {
                var result = message.Substring(11);
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    ShowNotification("Результат команды",
                        $"Команда выполнена на {computer.Name}\n\n{result}");
                });
            }
        }

        // ========== ОТПРАВКА КОМАНД КЛИЕНТАМ ==========

        /// <summary>
        /// Запрос метрик у конкретного клиента
        /// </summary>
        private async Task RequestMetricsFromClient (ComputerInfo computer)
        {
            if (computer?.Writer != null)
            {
                try
                {
                    await SendEncryptedMessage(computer.Writer, "GET_METRICS");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Ошибка запроса метрик от {computer.Name}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Обновление метрик всех подключенных компьютеров
        /// </summary>
        private async void RefreshAllMetrics ()
        {
            foreach (var computer in Computers.Where(c => c.Status == "Подключен"))
            {
                await RequestMetricsFromClient(computer);
            }
        }

        /// <summary>
        /// Обновление метрик выбранного компьютера
        /// </summary>
        private async void RefreshMetrics ()
        {
            if (SelectedComputer != null && SelectedComputer.Status == "Подключен")
            {
                await RequestMetricsFromClient(SelectedComputer);
            }
        }

        /// <summary>
        /// Отправка команды завершения процесса на выбранный компьютер
        /// </summary>
        private async void KillProcess (ProcessInfo process)
        {
            if (process != null && SelectedComputer?.Writer != null && SelectedComputer.Status == "Подключен")
            {
                var result = MessageBox.Show($"Завершить процесс {process.Name} (ID: {process.Id}) на {SelectedComputer.Name}?",
                    "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        await SendEncryptedMessage(SelectedComputer.Writer, $"KILL_PROCESS:{process.Id}");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        /// <summary>
        /// Отправка команды перезагрузки на выбранный компьютер
        /// </summary>
        private async void RebootComputer ()
        {
            if (SelectedComputer?.Writer != null && SelectedComputer.Status == "Подключен")
            {
                var result = MessageBox.Show($"Перезагрузить компьютер {SelectedComputer.Name}?\nКомпьютер будет перезагружен через 30 секунд.",
                    "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        await SendEncryptedMessage(SelectedComputer.Writer, "REBOOT");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        /// <summary>
        /// Отправка команды очистки временных файлов на выбранный компьютер
        /// </summary>
        private async void ClearTemp ()
        {
            if (SelectedComputer?.Writer != null && SelectedComputer.Status == "Подключен")
            {
                var result = MessageBox.Show($"Очистить временные файлы на {SelectedComputer.Name}?",
                    "Подтверждение", MessageBoxButton.YesNo, MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    try
                    {
                        await SendEncryptedMessage(SelectedComputer.Writer, "CLEAR_TEMP");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        // ========== ШИФРОВАНИЕ/ДЕШИФРОВАНИЕ ==========

        /// <summary>
        /// Дешифрование сообщения от клиента
        /// </summary>
        private string DecryptMessage (string encryptedMessage)
        {
            // Удаление BOM символов
            encryptedMessage = encryptedMessage.TrimStart('\uFEFF', '\u200B', '\uFFFE');
            try
            {
                return AesEncryption.DecryptFromBase64(encryptedMessage) ?? encryptedMessage;
            }
            catch
            {
                return encryptedMessage;
            }
        }

        /// <summary>
        /// Отправка зашифрованного сообщения клиенту
        /// </summary>
        private async Task SendEncryptedMessage (StreamWriter writer, string message)
        {
            try
            {
                var encrypted = AesEncryption.EncryptToBase64(message);
                if (encrypted != null)
                {
                    await writer.WriteLineAsync(encrypted);
                }
                else
                {
                    await writer.WriteLineAsync(message);
                }
            }
            catch
            {
                await writer.WriteLineAsync(message);
            }
        }

        // ========== ГРУППА: ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ ==========

        /// <summary>
        /// Показать уведомление пользователю
        /// </summary>
        private void ShowNotification (string title, string message)
        {
            try
            {
                MessageBox.Show(message, title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Ошибка показа уведомления: {ex.Message}");
            }
        }
    }
}