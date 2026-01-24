using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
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
        private static Timer _metricsTimer;
        private static bool _isRunningAsAdmin = false;
        private static ManualResetEvent _helpRequestEvent = new ManualResetEvent(false);
        private static Dictionary<int, ProcessInfoExtended> _processCache = new Dictionary<int, ProcessInfoExtended>( );

        [DllImport("kernel32.dll")]
        static extern IntPtr GetConsoleWindow ();

        [DllImport("user32.dll")]
        static extern bool ShowWindow (IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr FindWindow (string lpClassName, string lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetForegroundWindow (IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool MessageBox (int hWnd, string text, string caption, uint type);

        const int SW_HIDE = 0;
        const int SW_SHOW = 5;
        const int MB_OK = 0x00000000;
        const int MB_ICONINFORMATION = 0x00000040;

        static void Main (string [ ] args)
        {
            Console.Title = "Клиент СУМПК";
            Console.WriteLine("=== Клиент системы удаленного мониторинга ПК ===");

            _isRunningAsAdmin = IsRunningAsAdministrator( );
            Console.WriteLine($"Запуск от администратора: {_isRunningAsAdmin}");
            Console.WriteLine( );

            try
            {
                _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _cpuCounter.NextValue( );
            }
            catch
            {
                Console.WriteLine("Внимание: Не удалось инициализировать счетчик ЦП");
            }

            Thread helpThread = new Thread(HelpRequestThread);
            helpThread.IsBackground = true;
            helpThread.Start( );

            //Менять для подключения
            string serverIp = "127.0.0.1";

            ConnectToServer(serverIp);

            _metricsTimer = new Timer(SendMetrics, null, 0, 30000);

            Console.WriteLine("\n=== Управление ===");
            Console.WriteLine("Нажмите 'F9' для отправки запроса на помощь");
            Console.WriteLine("Нажмите 'Q' для выхода");
            Console.WriteLine("=================\n");

            // Основной цикл
            while (_isRunning)
            {
                try
                {
                    if (Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(true);
                        switch (key.Key)
                        {
                            case ConsoleKey.F9:
                                SendHelpRequest( );
                                break;
                            case ConsoleKey.T:
                                TestProcessKill( );
                                break;
                            case ConsoleKey.Q:
                                _isRunning = false;
                                Console.WriteLine("Завершение работы...");
                                break;
                        }
                    }

                    if (_client?.Connected == true)
                    {
                        CheckServerCommands( );
                    }
                    else
                    {
                        Console.WriteLine("Соединение потеряно. Попытка переподключения через 5 секунд...");
                        Thread.Sleep(5000);
                        ConnectToServer(serverIp);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Ошибка: {ex.Message}");
                }

                Thread.Sleep(100);
            }

            Disconnect( );
            Console.WriteLine("Клиент завершил работу. Нажмите любую клавишу...");
            Console.ReadKey( );
        }

        static void HelpRequestThread ()
        {
            while (_isRunning)
            {
                try
                {
                    if (_helpRequestEvent.WaitOne(1000))
                    {
                        _helpRequestEvent.Reset( );

                        ShowHelpNotification( );
                    }
                }
                catch { }
            }
        }

        static void ShowHelpNotification ()
        {
            try
            {
                MessageBox(0,
                    "Запрос на помощь отправлен администратору. Ожидайте помощи.",
                    "СУМПК - Запрос помощи",
                    MB_OK | MB_ICONINFORMATION);
            }
            catch
            {
                Console.WriteLine("\n[ЗАПРОС НА ПОМОЩЬ] Отправлен администратору!");
                Console.Beep(1000, 500);
                Console.Beep(1500, 500);
            }
        }

        static bool IsRunningAsAdministrator ()
        {
            try
            {
                var identity = WindowsIdentity.GetCurrent( );
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        static void ConnectToServer (string serverIp)
        {
            try
            {
                Console.WriteLine($"Подключаюсь к серверу {serverIp}:12345...");
                _client?.Close( );
                _client = new TcpClient( );
                _client.Connect(serverIp, 12345);
                Console.WriteLine("Успешно подключено к серверу");

                // Отправляем информацию о клиенте
                SendClientInfo( );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка подключения: {ex.Message}");
            }
        }

        static void SendClientInfo ()
        {
            try
            {
                var info = new
                {
                    MachineName = Environment.MachineName,
                    UserName = Environment.UserName,
                    OSVersion = Environment.OSVersion.ToString( ),
                    IsAdmin = _isRunningAsAdmin,
                    ProcessorCount = Environment.ProcessorCount,
                    MemoryGB = Math.Round(GetTotalMemoryGB( ), 2)
                };

                var infoJson = JsonSerializer.Serialize(info);
                SendMessage($"CLIENT_INFO:{infoJson}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки информации о клиенте: {ex.Message}");
            }
        }

        static double GetTotalMemoryGB ()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get( ))
                    {
                        var totalBytes = Convert.ToUInt64(obj [ "TotalPhysicalMemory" ]);
                        return Math.Round(totalBytes / 1024.0 / 1024.0 / 1024.0, 2);
                    }
                }
            }
            catch { }

            return 0;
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

                // Собираем процессы
                processes = GetAllProcesses( );
                metrics.ProcessCount = processes.Count;
                metrics.Processes = processes;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка сбора метрик: {ex.Message}");
            }

            return metrics;
        }

        static List<ProcessInfo> GetAllProcesses ()
        {
            try
            {
                var processes = Process.GetProcesses( );
                var results = new ConcurrentBag<ProcessInfo>( );
                var options = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Environment.ProcessorCount
                };

                Parallel.ForEach(processes, options, process =>
                {
                    try
                    {
                        if (process.Id == 0) return;

                        var processInfo = new ProcessInfo
                        {
                            Id = process.Id,
                            Name = process.ProcessName,
                            MemoryMB = Math.Round(process.WorkingSet64 / 1024.0 / 1024.0, 2),
                            CPU = GetProcessCpuUsage(process),
                        };

                        results.Add(processInfo);
                    }
                    catch
                    {
                        // Игнорируем процессы без доступа
                    }
                });

                return results
                    .OrderByDescending(p => p.MemoryMB)
                    .ToList( );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка получения процессов: {ex.Message}");
                return new List<ProcessInfo>( );
            }
        }

        static double GetProcessCpuUsage (Process process)
        {
            try
            {
                var startTime = DateTime.Now;
                var startCpuUsage = process.TotalProcessorTime;

                Thread.Sleep(500);

                var endTime = DateTime.Now;
                var endCpuUsage = process.TotalProcessorTime;

                var cpuUsedMs = (endCpuUsage - startCpuUsage).TotalMilliseconds;
                var totalMsPassed = (endTime - startTime).TotalMilliseconds;
                var cpuUsageTotal = cpuUsedMs / (Environment.ProcessorCount * totalMsPassed);

                return Math.Round(cpuUsageTotal * 100, 2);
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
                string query = $"SELECT ExecutablePath FROM Win32_Process WHERE ProcessId = {process.Id}";
                using (var searcher = new ManagementObjectSearcher(query))
                using (var results = searcher.Get( ))
                {
                    foreach (ManagementObject obj in results)
                    {
                        var path = obj [ "ExecutablePath" ]?.ToString( );
                        return !string.IsNullOrEmpty(path) ? path : null;
                    }
                }
                return null;  // вместо "Процесс не найден"
            }
            catch
            {
                return null;  // вместо "Нет доступа"
            }
        }

        static double GetMemoryUsage ()
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem"))
                {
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
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки сообщения: {ex.Message}");
            }
        }

        static void SendHelpRequest ()
        {
            try
            {
                SendMessage("HELP_REQUEST");
                Console.WriteLine("\nЗапрос на помощь отправлен серверу");
                Console.WriteLine("Администратор уведомлен и скоро свяжется с вами.");

                // Активируем событие запроса помощи
                _helpRequestEvent.Set( );

                // Звуковое уведомление
                Console.Beep(1000, 300);
                Console.Beep(1200, 300);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки запроса: {ex.Message}");
            }
        }

        static void TestProcessKill ()
        {
            try
            {
                Console.WriteLine("\n=== Тест завершения процесса ===");
                Console.Write("Введите имя процесса для завершения (например, notepad): ");
                string processName = Console.ReadLine( );

                if (!string.IsNullOrEmpty(processName))
                {
                    Console.WriteLine($"Попытка завершить процесс: {processName}");
                    KillProcessByName(processName, true);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка теста: {ex.Message}");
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
                            Console.WriteLine($"\n[СЕРВЕР] Получена команда: {command}");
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
            if (command == "GET_METRICS")
            {
                SendMetrics(null);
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
                Console.WriteLine("[СЕРВЕР] Подключение установлено");
            }
        }

        static void KillProcessById (int processId)
        {
            try
            {
                var process = Process.GetProcessById(processId);
                string processName = process.ProcessName;

                Console.WriteLine($"Завершение процесса: {processName} (ID: {processId})");

                bool gracefully = false;

                // Пытаемся завершить красиво (только для процессов с GUI)
                if (!process.HasExited)
                {
                    try
                    {
                        // Проверяем, есть ли у процесса главное окно
                        if (process.MainWindowHandle != IntPtr.Zero)
                        {
                            gracefully = process.CloseMainWindow( );

                            if (gracefully)
                            {
                                Console.WriteLine("Отправлен запрос на закрытие окна...");
                                if (process.WaitForExit(5000)) // Даем больше времени
                                {
                                    Console.WriteLine($"Процесс {processName} (ID: {processId}) завершился корректно");
                                    SendMessage($"CMD_RESULT:Процесс {processName} (ID: {processId}) завершен корректно");
                                    return;
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Если не удалось закрыть через окно, используем Kill
                    }

                    // Принудительное завершение
                    Console.WriteLine("Принудительное завершение процесса...");
                    process.Kill( );

                    // Ждем завершения
                    if (process.WaitForExit(10000)) // 10 секунд для Kill
                    {
                        Console.WriteLine($"Процесс {processName} (ID: {processId}) принудительно завершен");
                        SendMessage($"CMD_RESULT:Процесс {processName} (ID: {processId}) принудительно завершен");
                        return;
                    }
                    else
                    {
                        Console.WriteLine($"Не удалось завершить процесс {processName} (ID: {processId}) за отведенное время");
                        SendMessage($"CMD_RESULT:Не удалось завершить процесс {processName} (ID: {processId})");
                    }
                }
                else
                {
                    Console.WriteLine($"Процесс {processName} (ID: {processId}) уже завершен");
                    SendMessage($"CMD_RESULT:Процесс {processName} (ID: {processId}) уже завершен");
                }
            }
            catch (ArgumentException ex) when (ex.Message.Contains("is not running"))
            {
                Console.WriteLine($"Процесс с ID {processId} не найден (уже завершен)");
                SendMessage($"CMD_RESULT:Процесс с ID {processId} не найден");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("has exited"))
            {
                Console.WriteLine($"Процесс с ID {processId} уже завершен");
                SendMessage($"CMD_RESULT:Процесс с ID {processId} уже завершен");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка завершения процесса {processId}: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка завершения процесса {processId}: {ex.Message}");
            }
        }

        static void KillProcessByName (string processName, bool isTest = false)
        {
            try
            {
                Console.WriteLine($"Завершение процессов с именем: {processName}");

                var processes = Process.GetProcessesByName(processName.Replace(".exe", ""));
                int killedCount = 0;
                int totalCount = processes.Length;

                if (totalCount == 0)
                {
                    Console.WriteLine($"Процессы с именем '{processName}' не найдены");
                    if (!isTest) SendMessage($"CMD_RESULT:Процессы с именем '{processName}' не найдены");
                    return;
                }

                foreach (var process in processes)
                {
                    try
                    {
                        Console.WriteLine($"Завершение: {process.ProcessName} (ID: {process.Id})");

                        if (process.CloseMainWindow( ))
                        {
                            if (!process.WaitForExit(2000))
                            {
                                process.Kill( );
                            }
                        }
                        else
                        {
                            process.Kill( );
                        }

                        process.WaitForExit(1000);
                        killedCount++;
                        Console.WriteLine($"Процесс завершен");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Ошибка: {ex.Message}");
                    }
                }

                var remaining = Process.GetProcessesByName(processName.Replace(".exe", ""));
                if (remaining.Length == 0)
                {
                    Console.WriteLine($"Все процессы ({killedCount}/{totalCount}) успешно завершены");
                    if (!isTest) SendMessage($"CMD_RESULT:Процессы {processName}: завершено {killedCount}/{totalCount}");
                }
                else
                {
                    Console.WriteLine($"Завершено {killedCount}/{totalCount}. Осталось процессов: {remaining.Length}");
                    if (!isTest) SendMessage($"CMD_RESULT:Процессы {processName}: завершено {killedCount}/{totalCount}, осталось {remaining.Length}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка завершения процесса {processName}: {ex.Message}");
                if (!isTest) SendMessage($"CMD_RESULT:Ошибка завершения процесса {processName}: {ex.Message}");
            }
        }

        static void RebootComputer ()
        {
            try
            {
                Console.WriteLine("\nВНИМАНИЕ: Перезагрузка компьютера!");
                Console.WriteLine("Компьютер будет перезагружен через 60 секунд.");
                Console.WriteLine("Для отмены введите: shutdown /a");

                Process.Start("shutdown", "/r /t 60 /c \"Перезагрузка инициирована системой удаленного мониторинга СУМПК\"");
                SendMessage("CMD_RESULT:Команда перезагрузки выполнена. Перезагрузка через 60 секунд.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка перезагрузки: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка перезагрузки: {ex.Message}");
            }
        }

        static void ShutdownComputer ()
        {
            try
            {
                Console.WriteLine("\nВНИМАНИЕ: Выключение компьютера!");
                Console.WriteLine("Компьютер будет выключен через 60 секунд.");
                Console.WriteLine("Для отмены введите: shutdown /a");

                Process.Start("shutdown", "/s /t 60 /c \"Выключение инициировано системой удаленного мониторинга СУМПК\"");
                SendMessage("CMD_RESULT:Команда выключения выполнена. Выключение через 60 секунд.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка выключения: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка выключения: {ex.Message}");
            }
        }

        static void ClearTempFolders ()
        {
            try
            {
                Console.WriteLine("Очистка временных файлов...");
                var tempPaths = new [ ]
                {
                    Path.GetTempPath(),
                    Environment.GetEnvironmentVariable("TEMP"),
                    @"C:\Windows\Temp"
                };

                int deletedFiles = 0;
                long freedSpace = 0;

                foreach (var tempPath in tempPaths.Distinct( ).Where(Directory.Exists))
                {
                    try
                    {
                        var files = Directory.GetFiles(tempPath, "*.*", SearchOption.TopDirectoryOnly);
                        foreach (var file in files)
                        {
                            try
                            {
                                var fileInfo = new FileInfo(file);
                                if (IsFileLocked(fileInfo)) continue;

                                freedSpace += fileInfo.Length;
                                File.Delete(file);
                                deletedFiles++;
                            }
                            catch { }
                        }
                    }
                    catch { }
                }

                Console.WriteLine($"Очистка Temp завершена");
                Console.WriteLine($"Удалено файлов: {deletedFiles}");
                Console.WriteLine($"Освобождено: {freedSpace / 1024 / 1024} МБ");
                SendMessage($"CMD_RESULT:Очистка Temp завершена. Удалено файлов: {deletedFiles}, освобождено: {freedSpace / 1024 / 1024} МБ");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка очистки Temp: {ex.Message}");
                SendMessage($"CMD_RESULT:Ошибка очистки Temp: {ex.Message}");
            }
        }

        static bool IsFileLocked (FileInfo file)
        {
            try
            {
                using (FileStream stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    stream.Close( );
                }
            }
            catch (IOException)
            {
                return true;
            }

            return false;
        }

        static void GetServicesList ()
        {
            try
            {
                var searcher = new ManagementObjectSearcher("SELECT Name, DisplayName, State FROM Win32_Service");
                var result = new StringBuilder( );
                result.AppendLine("Список служб:");
                result.AppendLine("======================================");

                int count = 0;
                foreach (ManagementObject service in searcher.Get( ))
                {
                    var name = service [ "Name" ]?.ToString( ) ?? "N/A";
                    var displayName = service [ "DisplayName" ]?.ToString( ) ?? "N/A";
                    var state = service [ "State" ]?.ToString( ) ?? "N/A";

                    result.AppendLine($"{displayName} ({name}) - {state}");
                    count++;

                    if (count >= 50)
                    {
                        result.AppendLine($"... и еще {searcher.Get( ).Count - 50} служб");
                        break;
                    }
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
                    var freeSpaceGB = drive.TotalFreeSpace / 1024.0 / 1024.0 / 1024.0;
                    var totalSizeGB = drive.TotalSize / 1024.0 / 1024.0 / 1024.0;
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
                Console.WriteLine($"Запуск процесса: {processName}");
                Process.Start(processName);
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
                Console.WriteLine("Перезапуск проводника Windows...");

                foreach (var process in Process.GetProcessesByName("explorer"))
                {
                    try
                    {
                        process.Kill( );
                    }
                    catch { }
                }

                Thread.Sleep(2000);

                Process.Start("explorer.exe");

                Console.WriteLine("✓ Проводник перезапущен");
                SendMessage("CMD_RESULT:Проводник Windows успешно перезапущен");
            }
            catch (Exception ex)
            {onso
                Cle.WriteLine($"Ошибка перезапуска проводника: {ex.Message}");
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
    }

    public class ProcessInfoExtended
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public double CPU { get; set; }
        public double MemoryMB { get; set; }
        public string Path { get; set; }
        public string User { get; set; }
        public int SessionId { get; set; }
        public DateTime StartTime { get; set; }
        public TimeSpan TotalProcessorTime { get; set; }
    }
}