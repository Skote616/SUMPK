using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ClientApp
{
    class Program
    {
        private static TcpClient _client;
        private static bool _isRunning = true;
        private static PerformanceCounter _cpuCounter;
        private static Dictionary<int, PerformanceCounter> _processCpuCounters = new Dictionary<int, PerformanceCounter>( );
        private static Timer _metricsTimer;

        [DllImport("kernel32.dll")]
        static extern IntPtr GetConsoleWindow ();

        [DllImport("user32.dll")]
        static extern bool ShowWindow (IntPtr hWnd, int nCmdShow);

        const int SW_HIDE = 0;
        const int SW_SHOW = 5;

        static void Main (string [ ] args)
        {
            // Скрываем консольное окно (работает в фоновом режиме)
            var handle = GetConsoleWindow( );
            ShowWindow(handle, SW_HIDE);

            Console.Title = "Клиент СУМПК";
            Console.WriteLine("=== Клиент системы удаленного мониторинга ПК ===");
            Console.WriteLine( );

            try
            {
                _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _cpuCounter.NextValue( ); // Первое чтение всегда 0
            }
            catch
            {
                Console.WriteLine("Внимание: Не удалось инициализировать счетчик ЦП");
            }

            //Поменять при демонстрации
            string serverIp = "127.0.0.1";

            ConnectToServer(serverIp);

            // Таймер для отправки метрик каждые 15 секунд
            _metricsTimer = new Timer(SendMetrics, null, 0, 15000);

            Console.WriteLine("\n=== Система запущена в фоновом режиме ===");
            Console.WriteLine("Для управления используйте серверное приложение");
            Console.WriteLine("Для выхода нажмите Ctrl+C\n");

            // Основной цикл обработки команд от сервера
            while (_isRunning)
            {
                try
                {
                    if (_client?.Connected == true)
                    {
                        CheckServerCommands( );
                    }
                    else
                    {
                        Console.WriteLine("Соединение потеряно. Попытка переподключения...");
                        Thread.Sleep(5000);
                        ConnectToServer(serverIp);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Ошибка: {ex.Message}");
                }

                Thread.Sleep(1000);
            }

            Disconnect( );
        }

        static void ConnectToServer (string serverIp)
        {
            try
            {
                Console.WriteLine($"Подключаюсь к серверу {serverIp}:12345...");
                _client = new TcpClient( );
                _client.Connect(serverIp, 12345);
                Console.WriteLine("✓ Успешно подключено к серверу");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"✗ Ошибка подключения: {ex.Message}");
                Thread.Sleep(5000);
            }
        }

        static void SendMetrics (object state)
        {
            if (_client?.Connected != true) return;

            try
            {
                var metrics = CollectSystemMetrics( );
                var metricsJson = JsonSerializer.Serialize(metrics);
                SendMessage($"METRICS:{metricsJson}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки метрик: {ex.Message}");
            }
        }

        static SystemMetrics CollectSystemMetrics ()
        {
            var metrics = new SystemMetrics( );
            var processes = new List<ProcessInfo>( );

            try
            {
                // Загрузка ЦП
                if (_cpuCounter != null)
                {
                    metrics.CPU = Math.Round(_cpuCounter.NextValue( ), 1);
                }
                else
                {
                    metrics.CPU = new Random( ).Next(5, 80);
                }

                // Загрузка ОЗУ
                metrics.RAM = GetMemoryUsage( );

                // Сбор информации о процессах
                var processList = Process.GetProcesses( );
                metrics.ProcessCount = processList.Length;

                // Собираем детальную информацию о процессах
                foreach (var process in processList.Take(50)) // Ограничиваем количество
                {
                    try
                    {
                        var processInfo = new ProcessInfo
                        {
                            Id = process.Id,
                            Name = process.ProcessName,
                            MemoryMB = Math.Round(process.WorkingSet64 / 1024.0 / 1024.0, 2),
                            CPU = GetProcessCpuUsage(process.Id),
                            Path = GetProcessPath(process)
                        };

                        processes.Add(processInfo);
                    }
                    catch
                    {
                        // Пропускаем процессы, к которым нет доступа
                    }
                }

                metrics.Processes = processes;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка сбора метрик: {ex.Message}");
            }

            return metrics;
        }

        static double GetProcessCpuUsage (int processId)
        {
            try
            {
                if (!_processCpuCounters.ContainsKey(processId))
                {
                    var process = Process.GetProcessById(processId);
                    var counter = new PerformanceCounter("Process", "% Processor Time", process.ProcessName);
                    counter.NextValue( ); // Первое чтение всегда 0
                    _processCpuCounters [ processId ] = counter;
                }

                Thread.Sleep(100); // Небольшая пауза для аккуратного измерения
                return Math.Round(_processCpuCounters [ processId ].NextValue( ) / Environment.ProcessorCount, 2);
            }
            catch
            {
                return 0;
            }
        }

        static string GetProcessPath (Process process)
        {
            try
            {
                return process.MainModule?.FileName ?? "Нет доступа";
            }
            catch
            {
                return "Нет доступа";
            }
        }

        static double GetMemoryUsage ()
        {
            try
            {
                var searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
                foreach (ManagementObject obj in searcher.Get( ))
                {
                    var total = Convert.ToUInt64(obj [ "TotalVisibleMemorySize" ]);
                    var free = Convert.ToUInt64(obj [ "FreePhysicalMemory" ]);

                    if (total > 0)
                    {
                        var used = total - free;
                        return Math.Round((double) used / total * 100, 1);
                    }
                }
            }
            catch
            {
                return new Random( ).Next(30, 90);
            }

            return 0;
        }

        static void SendMessage (string message)
        {
            try
            {
                var stream = _client.GetStream( );
                var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
                writer.WriteLine(message);
            }
            catch
            {
                // Игнорируем ошибки отправки
            }
        }

        static void CheckServerCommands ()
        {
            try
            {
                var stream = _client.GetStream( );
                if (stream.DataAvailable)
                {
                    var reader = new StreamReader(stream, Encoding.UTF8);
                    while (stream.DataAvailable)
                    {
                        var command = reader.ReadLine( );
                        if (!string.IsNullOrEmpty(command))
                        {
                            ProcessCommand(command);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка чтения команд: {ex.Message}");
            }
        }

        static void ProcessCommand (string command)
        {
            Console.WriteLine($"Получена команда от сервера: {command}");

            if (command == "GET_METRICS")
            {
                SendMetrics(null); // Немедленно отправляем метрики
            }
            else if (command.StartsWith("KILL_PROCESS:"))
            {
                var param = command.Substring(13);
                if (int.TryParse(param, out int processId))
                {
                    KillProcessById(processId);
                }
                else
                {
                    KillProcessByName(param);
                }
            }
            else if (command == "REBOOT")
            {
                RebootComputer( );
            }
            else if (command == "SHUTDOWN")
            {
                ShutdownComputer( );
            }
            else if (command == "CLEAR_TEMP")
            {
                ClearTempFolders( );
            }
            else if (command == "GET_SERVICES")
            {
                GetServicesList( );
            }
            else if (command == "GET_DISKS")
            {
                GetDisksInfo( );
            }
            else if (command.StartsWith("RUN_PROCESS:"))
            {
                var processName = command.Substring(12);
                RunProcess(processName);
            }
            else if (command.StartsWith("CMD:"))
            {
                var cmd = command.Substring(4);
                ExecuteCommand(cmd);
            }
            else if (command == "RESTART_EXPLORER")
            {
                RestartExplorer( );
            }
            else if (command == "HELLO")
            {
                Console.WriteLine("Сервер приветствует клиента");
            }
        }

        static void KillProcessById (int processId)
        {
            try
            {
                var process = Process.GetProcessById(processId);
                process.Kill( );
                Console.WriteLine($"Процесс {process.ProcessName} (ID: {processId}) завершен");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка завершения процесса {processId}: {ex.Message}");
            }
        }

        static void KillProcessByName (string processName)
        {
            try
            {
                var processes = Process.GetProcessesByName(processName.Replace(".exe", ""));
                foreach (var process in processes)
                {
                    process.Kill( );
                    Console.WriteLine($"Процесс {processName} (ID: {process.Id}) завершен");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка завершения процесса {processName}: {ex.Message}");
            }
        }

        static void RebootComputer ()
        {
            Console.WriteLine("Инициирована перезагрузка компьютера...");
            Process.Start("shutdown", "/r /t 30 /c \"Перезагрузка инициирована системой удаленного мониторинга. Компьютер перезагрузится через 30 секунд.\"");
        }

        static void ShutdownComputer ()
        {
            Console.WriteLine("Инициировано выключение компьютера...");
            Process.Start("shutdown", "/s /t 30 /c \"Выключение инициировано системой удаленного мониторинга. Компьютер выключится через 30 секунд.\"");
        }

        static void ClearTempFolders ()
        {
            try
            {
                var tempPaths = new [ ]
                {
                    Path.GetTempPath(),
                    @"C:\Windows\Temp",
                    Environment.GetEnvironmentVariable("TEMP")
                };

                int deletedFiles = 0;
                long freedSpace = 0;

                foreach (var tempPath in tempPaths.Distinct( ).Where(Directory.Exists))
                {
                    var files = Directory.GetFiles(tempPath, "*.*", SearchOption.TopDirectoryOnly);
                    foreach (var file in files)
                    {
                        try
                        {
                            var fileInfo = new FileInfo(file);
                            freedSpace += fileInfo.Length;
                            File.Delete(file);
                            deletedFiles++;
                        }
                        catch { }
                    }
                }

                Console.WriteLine($"Очистка Temp завершена. Удалено файлов: {deletedFiles}, освобождено: {freedSpace / 1024 / 1024} МБ");
                SendMessage($"CMD_RESULT:Очистка Temp завершена. Удалено файлов: {deletedFiles}, освобождено: {freedSpace / 1024 / 1024} МБ");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка очистки Temp: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка очистки Temp: {ex.Message}");
            }
        }

        static void GetServicesList ()
        {
            try
            {
                var searcher = new ManagementObjectSearcher("SELECT Name, DisplayName, State FROM Win32_Service");
                var result = new StringBuilder( );
                result.AppendLine("Список служб:");
                result.AppendLine("======================================");

                foreach (ManagementObject service in searcher.Get( ))
                {
                    var name = service [ "Name" ]?.ToString( ) ?? "N/A";
                    var displayName = service [ "DisplayName" ]?.ToString( ) ?? "N/A";
                    var state = service [ "State" ]?.ToString( ) ?? "N/A";

                    result.AppendLine($"{displayName} ({name}) - {state}");
                }

                SendMessage($"CMD_RESULT:{result.ToString( )}");
            }
            catch (Exception ex)
            {
                SendMessage($"CMD_RESULT:Ошибка получения списка служб: {ex.Message}");
            }
        }

        static void GetDisksInfo ()
        {
            try
            {
                var drives = DriveInfo.GetDrives( );
                var result = new StringBuilder( );
                result.AppendLine("Информация о дисках:");
                result.AppendLine("======================================");

                foreach (var drive in drives.Where(d => d.IsReady))
                {
                    var freeSpaceGB = drive.TotalFreeSpace / 1024 / 1024 / 1024;
                    var totalSizeGB = drive.TotalSize / 1024 / 1024 / 1024;
                    var usedSpaceGB = totalSizeGB - freeSpaceGB;
                    var percentUsed = totalSizeGB > 0 ? (usedSpaceGB * 100 / totalSizeGB) : 0;

                    result.AppendLine($"{drive.Name} ({drive.DriveType})");
                    result.AppendLine($"  Всего: {totalSizeGB:N1} ГБ");
                    result.AppendLine($"  Свободно: {freeSpaceGB:N1} ГБ");
                    result.AppendLine($"  Занято: {usedSpaceGB:N1} ГБ ({percentUsed:N1}%)");
                    result.AppendLine($"  Файловая система: {drive.DriveFormat}");
                    result.AppendLine( );
                }

                SendMessage($"CMD_RESULT:{result.ToString( )}");
            }
            catch (Exception ex)
            {
                SendMessage($"CMD_RESULT:Ошибка получения информации о дисках: {ex.Message}");
            }
        }

        static void RunProcess (string processName)
        {
            try
            {
                Process.Start(processName);
                Console.WriteLine($"Запущен процесс: {processName}");
                SendMessage($"CMD_RESULT:Процесс {processName} успешно запущен");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка запуска процесса {processName}: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка запуска процесса {processName}: {ex.Message}");
            }
        }

        static void ExecuteCommand (string cmd)
        {
            try
            {
                var process = new Process( );
                process.StartInfo.FileName = "cmd.exe";
                process.StartInfo.Arguments = $"/c {cmd}";
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.StartInfo.CreateNoWindow = true;

                process.Start( );

                var output = process.StandardOutput.ReadToEnd( );
                var error = process.StandardError.ReadToEnd( );

                process.WaitForExit( );

                var result = string.IsNullOrEmpty(error) ? output : $"Ошибка: {error}\n\nВывод: {output}";
                SendMessage($"CMD_RESULT:{result}");
            }
            catch (Exception ex)
            {
                SendMessage($"CMD_RESULT:Ошибка выполнения команды: {ex.Message}");
            }
        }

        static void RestartExplorer ()
        {
            try
            {
                // Завершаем explorer.exe
                foreach (var process in Process.GetProcessesByName("explorer"))
                {
                    process.Kill( );
                }

                Thread.Sleep(2000);

                // Запускаем explorer.exe снова
                Process.Start("explorer.exe");

                SendMessage("CMD_RESULT:Проводник Windows успешно перезапущен");
            }
            catch (Exception ex)
            {
                SendMessage($"CMD_RESULT:Ошибка перезапуска проводника: {ex.Message}");
            }
        }

        static void Disconnect ()
        {
            _isRunning = false;
            _metricsTimer?.Dispose( );
            _client?.Close( );
        }
    }

    // Классы для передачи данных
    public class SystemMetrics
    {
        public double CPU { get; set; }
        public double RAM { get; set; }
        public int ProcessCount { get; set; }
        public List<ProcessInfo> Processes { get; set; } = new List<ProcessInfo>( );
    }

    public class ProcessInfo
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public double CPU { get; set; }
        public double MemoryMB { get; set; }
        public string Path { get; set; }
    }
}