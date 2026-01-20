using ServerApp.Models;
using ServerApp.Views;
using System;
using System.Collections.Generic;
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
        private TcpListener _server;
        private CancellationTokenSource _cts;
        private ComputerInfo _selectedComputer;
        private string _connectionStatus = "Сервер не запущен";
        private Timer _autoRefreshTimer;
        private RemoteCommand _selectedCommand;

        public ObservableCollection<ComputerInfo> Computers { get; } = new ObservableCollection<ComputerInfo>( );
        public ObservableCollection<RemoteCommand> AvailableCommands { get; } = new ObservableCollection<RemoteCommand>( );

        public ComputerInfo SelectedComputer
        {
            get => _selectedComputer;
            set
            {
                if (SetProperty(ref _selectedComputer, value))
                {
                    OnPropertyChanged(nameof(SelectedComputer));
                }
            }
        }

        public string ConnectionStatus
        {
            get => _connectionStatus;
            set => SetProperty(ref _connectionStatus, value);
        }

        public RemoteCommand SelectedCommand
        {
            get => _selectedCommand;
            set => SetProperty(ref _selectedCommand, value);
        }

        public ICommand StartServerCommand { get; }
        public ICommand StopServerCommand { get; }
        public ICommand RefreshAllCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand KillProcessCommand { get; }
        public ICommand RebootCommand { get; }
        public ICommand ClearTempCommand { get; }
        public ICommand ExecuteCommand { get; }

        public MainViewModel ()
        {
            /*InitializeCommands( );*/
            StartServerCommand = new RelayCommand(StartServer, CanStartServer);
            StopServerCommand = new RelayCommand(StopServer, CanStopServer);
            RefreshAllCommand = new RelayCommand(RefreshAllMetrics);
            RefreshCommand = new RelayCommand(RefreshMetrics, CanControlComputer);
            KillProcessCommand = new RelayCommand<ProcessInfo>(KillProcess, CanKillProcess);
            RebootCommand = new RelayCommand(RebootComputer, CanControlComputer);
            ClearTempCommand = new RelayCommand(ClearTemp, CanControlComputer);
            ExecuteCommand = new RelayCommand(ExecuteCustomCommand, CanExecuteCustomCommand);

            InitializeAutoRefresh( );
        }

        /*private void InitializeCommands ()
        {
            AvailableCommands.Add(new RemoteCommand { Name = "Получить список служб", Code = "GET_SERVICES" });
            AvailableCommands.Add(new RemoteCommand { Name = "Получить список дисков", Code = "GET_DISKS" });
            AvailableCommands.Add(new RemoteCommand { Name = "Открыть калькулятор", Code = "RUN_PROCESS:calc.exe" });
            AvailableCommands.Add(new RemoteCommand { Name = "Открыть блокнот", Code = "RUN_PROCESS:notepad.exe" });
            AvailableCommands.Add(new RemoteCommand { Name = "Показать IP конфигурацию", Code = "CMD:ipconfig /all" });
            AvailableCommands.Add(new RemoteCommand { Name = "Список сетевых подключений", Code = "CMD:netstat -an" });
            AvailableCommands.Add(new RemoteCommand { Name = "Выключить компьютер", Code = "SHUTDOWN" });
            AvailableCommands.Add(new RemoteCommand { Name = "Перезапустить проводник", Code = "RESTART_EXPLORER" });
        }*/

        private void InitializeAutoRefresh ()
        {
            _autoRefreshTimer = new Timer(15000); // 15 секунд
            _autoRefreshTimer.Elapsed += async (s, e) => await AutoRefreshMetrics( );
            _autoRefreshTimer.AutoReset = true;
        }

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

        private bool CanStartServer () => _server == null || !_server.Server.IsBound;
        private bool CanStopServer () => _server != null && _server.Server.IsBound;
        private bool CanControlComputer () => SelectedComputer != null && SelectedComputer.Status == "Подключен";
        private bool CanKillProcess (ProcessInfo process) => process != null && SelectedComputer != null && SelectedComputer.Status == "Подключен";
        private bool CanExecuteCustomCommand () => SelectedComputer != null && SelectedComputer.Status == "Подключен" && SelectedCommand != null;

        private async void StartServer ()
        {
            try
            {
                _cts = new CancellationTokenSource( );
                _server = new TcpListener(IPAddress.Any, 12345);
                _server.Start( );
                ConnectionStatus = "Сервер запущен на порту 12345";
                _autoRefreshTimer.Start( );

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

                    // Отправляем приветственное сообщение и запрашиваем метрики
                    await writer.WriteLineAsync("HELLO");
                    await writer.WriteLineAsync("GET_METRICS");

                    while (client.Connected && !_cts.Token.IsCancellationRequested)
                    {
                        if (stream.DataAvailable)
                        {
                            var message = await reader.ReadLineAsync( );
                            if (!string.IsNullOrEmpty(message))
                            {
                                await ProcessClientMessage(message, computer);
                            }
                        }

                        // Обновляем время работы
                        if (computer != null)
                        {
                            computer.Uptime = (DateTime.Now - computer.LastUpdate).ToString(@"hh\:mm\:ss");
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

        private async Task ProcessClientMessage (string message, ComputerInfo computer)
        {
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

                        // Обновляем список процессов
                        computer.Processes.Clear( );
                        foreach (var process in metrics.Processes.OrderByDescending(p => p.MemoryMB).Take(50))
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
                    MessageBox.Show($"Запрос на помощь от {computer.Name} ({computer.IP})",
                        "Запрос помощи",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                });
            }
            else if (message.StartsWith("CMD_RESULT:"))
            {
                var result = message.Substring(10);
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    MessageBox.Show($"Результат команды от {computer.Name}:\n\n{result}",
                        "Результат выполнения",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                });
            }
        }

        private async Task RequestMetricsFromClient (ComputerInfo computer)
        {
            if (computer?.Writer != null)
            {
                try
                {
                    await computer.Writer.WriteLineAsync("GET_METRICS");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Ошибка запроса метрик от {computer.Name}: {ex.Message}");
                }
            }
        }

        public void StopServer ()
        {
            try
            {
                _autoRefreshTimer.Stop( );
                _cts?.Cancel( );
                _server?.Stop( );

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

        private async void RefreshAllMetrics ()
        {
            foreach (var computer in Computers.Where(c => c.Status == "Подключен"))
            {
                await RequestMetricsFromClient(computer);
            }
        }

        private async void RefreshMetrics ()
        {
            if (SelectedComputer != null && SelectedComputer.Status == "Подключен")
            {
                await RequestMetricsFromClient(SelectedComputer);
            }
        }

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
                        await SelectedComputer.Writer.WriteLineAsync($"KILL_PROCESS:{process.Id}");
                        MessageBox.Show($"Команда завершения процесса отправлена на {SelectedComputer.Name}",
                            "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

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
                        await SelectedComputer.Writer.WriteLineAsync("REBOOT");
                        MessageBox.Show($"Команда перезагрузки отправлена на {SelectedComputer.Name}",
                            "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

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
                        await SelectedComputer.Writer.WriteLineAsync("CLEAR_TEMP");
                        MessageBox.Show($"Команда очистки Temp отправлена на {SelectedComputer.Name}",
                            "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
        }

        private async void ExecuteCustomCommand ()
        {
            if (SelectedComputer?.Writer != null && SelectedComputer.Status == "Подключен" && SelectedCommand != null)
            {
                try
                {
                    await SelectedComputer.Writer.WriteLineAsync(SelectedCommand.Code);
                    MessageBox.Show($"Команда '{SelectedCommand.Name}' отправлена на {SelectedComputer.Name}",
                        "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Ошибка: {ex.Message}", "Ошибка",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }

    // Вспомогательные классы
    public class ComputerInfo :ViewModelBase
    {
        private string _name;
        private string _ip;
        private string _status = "Ожидание";
        private double _cpu;
        private double _ram;
        private int _processCount;
        private DateTime _lastUpdate;
        private string _uptime = "0:00:00";
        private ObservableCollection<ProcessInfo> _processes = new ObservableCollection<ProcessInfo>( );

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public string IP
        {
            get => _ip;
            set => SetProperty(ref _ip, value);
        }

        public string Status
        {
            get => _status;
            set => SetProperty(ref _status, value);
        }

        public double CPU
        {
            get => _cpu;
            set => SetProperty(ref _cpu, value);
        }

        public double RAM
        {
            get => _ram;
            set => SetProperty(ref _ram, value);
        }

        public int ProcessCount
        {
            get => _processCount;
            set => SetProperty(ref _processCount, value);
        }

        public DateTime LastUpdate
        {
            get => _lastUpdate;
            set => SetProperty(ref _lastUpdate, value);
        }

        public string Uptime
        {
            get => _uptime;
            set => SetProperty(ref _uptime, value);
        }

        public ObservableCollection<ProcessInfo> Processes
        {
            get => _processes;
            set => SetProperty(ref _processes, value);
        }

        // Не привязывается к UI, используется для отправки команд
        public StreamWriter Writer { get; set; }
    }

    public class SystemMetrics
    {
        public double CPU { get; set; }
        public double RAM { get; set; }
        public int ProcessCount { get; set; }
        public List<ProcessInfo> Processes { get; set; } = new List<ProcessInfo>( );
    }

    public class ProcessInfo :ViewModelBase
    {
        private int _id;
        private string _name;
        private double _cpu;
        private double _memoryMB;
        private string _path;

        public int Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public double CPU
        {
            get => _cpu;
            set => SetProperty(ref _cpu, value);
        }

        public double MemoryMB
        {
            get => _memoryMB;
            set => SetProperty(ref _memoryMB, value);
        }

        public string Path
        {
            get => _path;
            set => SetProperty(ref _path, value);
        }
    }

    public class RemoteCommand :ViewModelBase
    {
        private string _name;
        private string _code;

        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public string Code
        {
            get => _code;
            set => SetProperty(ref _code, value);
        }
    }
}