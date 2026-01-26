using ClientApp.Models;
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace ClientApp
{
    class Program
    {
        // ========== ПОЛЯ И КОНСТАНТЫ ==========
        private static TcpClient _client;
        private static bool _isRunning = true;
        private static PerformanceCounter _cpuCounter;
        private static Timer _metricsTimer;
        private static bool _isRunningAsAdmin = false;
        private static ManualResetEvent _helpRequestEvent = new ManualResetEvent(false);

        // WinAPI импорты для работы с окнами
        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow ();
        [DllImport("user32.dll")] static extern bool ShowWindow (IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr FindWindow (string lpClassName, string lpWindowName);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetForegroundWindow (IntPtr hWnd);
        [DllImport("user32.dll")] static extern bool MessageBox (int hWnd, string text, string caption, uint type);

        const int SW_HIDE = 0;
        const int SW_SHOW = 5;
        const int MB_OK = 0x00000000;
        const int MB_ICONINFORMATION = 0x00000040;

        // ========== ОСНОВНОЙ МЕТОД ==========
        static void Main (string [ ] args)
        {
            Console.Title = "Клиент СУМПК";
            Console.WriteLine("=== Клиент системы удаленного мониторинга ПК ===");

            _isRunningAsAdmin = IsRunningAsAdministrator( );
            Console.WriteLine($"Запуск от администратора: {_isRunningAsAdmin}");
            Console.WriteLine( );

            // Инициализация счетчика CPU
            try
            {
                _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                _cpuCounter.NextValue( );
            }
            catch
            {
                Console.WriteLine("Внимание: Не удалось инициализировать счетчик ЦП");
            }

            // Запуск потока для обработки запросов помощи
            Thread helpThread = new Thread(HelpRequestThread);
            helpThread.IsBackground = true;
            helpThread.Start( );

            string serverIp = "127.0.0.1"; // TODO: Вынести в конфиг
            ConnectToServer(serverIp);

            // Таймер для периодической отправки метрик (каждые 30 секунд)
            _metricsTimer = new Timer(SendMetrics, null, 0, 30000);

            Console.WriteLine("\n=== Управление ===");
            Console.WriteLine("Нажмите 'F9' для отправки запроса на помощь");
            Console.WriteLine("Нажмите 'Q' для выхода");
            Console.WriteLine("=================\n");

            // Основной цикл программы
            while (_isRunning)
            {
                try
                {
                    // Обработка нажатий клавиш
                    if (Console.KeyAvailable)
                    {
                        var key = Console.ReadKey(true);
                        switch (key.Key)
                        {
                            case ConsoleKey.F9:
                                SendHelpRequest( );
                                break;
                            case ConsoleKey.Q:
                                _isRunning = false;
                                Console.WriteLine("Завершение работы...");
                                break;
                        }
                    }

                    // Проверка соединения и команд от сервера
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

        // ========== ГРУППА: УПРАВЛЕНИЕ ПОМОЩЬЮ ==========

        /// <summary>
        /// Фоновый поток для обработки запросов помощи
        /// </summary>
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

        /// <summary>
        /// Показ уведомления о запросе помощи
        /// </summary>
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

        // ========== ГРУППА: СЕТЕВОЕ ВЗАИМОДЕЙСТВИЕ ==========

        /// <summary>
        /// Подключение к серверу
        /// </summary>
        static void ConnectToServer (string serverIp)
        {
            try
            {
                Console.WriteLine($"Подключаюсь к серверу {serverIp}:12345...");
                _client?.Close( );
                _client = new TcpClient( );
                _client.Connect(serverIp, 12345);
                Console.WriteLine("Успешно подключено к серверу");
                SendClientInfo( );
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка подключения: {ex.Message}");
            }
        }

        /// <summary>
        /// Отправка зашифрованного сообщения на сервер
        /// </summary>
        static void SendMessage (string message)
        {
            try
            {
                var encrypted = AesEncryption.EncryptToBase64(message);
                if (encrypted == null)
                {
                    Console.WriteLine("Ошибка шифрования сообщения");
                    return;
                }

                var stream = _client.GetStream( );
                var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
                writer.WriteLine(encrypted);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки зашифрованного сообщения: {ex.Message}");
            }
        }

        /// <summary>
        /// Проверка команд от сервера
        /// </summary>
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
                        var encryptedCommand = reader.ReadLine( );
                        if (!string.IsNullOrEmpty(encryptedCommand))
                        {
                            var command = AesEncryption.DecryptFromBase64(encryptedCommand);
                            if (!string.IsNullOrEmpty(command))
                            {
                                Console.WriteLine($"\n[СЕРВЕР] Получена команда: {command}");
                                ProcessCommand(command);
                            }
                            else
                            {
                                Console.WriteLine("[СЕРВЕР] Не удалось расшифровать команду");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка чтения команд: {ex.Message}");
            }
        }

        /// <summary>
        /// Обработка полученной команды от сервера
        /// </summary>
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
            else if (command == "CLEAR_TEMP")
            {
                ClearTempFolders( );
            }
        }

        /// <summary>
        /// Отправка запроса на помощь
        /// </summary>
        static void SendHelpRequest ()
        {
            try
            {
                SendMessage("HELP_REQUEST");
                Console.WriteLine("\nЗапрос на помощь отправлен серверу");
                Console.WriteLine("Администратор уведомлен и скоро свяжется с вами.");
                _helpRequestEvent.Set( );
                Console.Beep(1000, 300);
                Console.Beep(1200, 300);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Ошибка отправки запроса: {ex.Message}");
            }
        }

        /// <summary>
        /// Отправка информации о клиенте
        /// </summary>
        static void SendClientInfo ()
        {
            try
            {
                var info = new
                {
                    MachineName = Environment.MachineName,
                    UserName = Environment.UserName,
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

        // ========== ГРУППА: СБОР И ОТПРАВКА МЕТРИК ==========

        /// <summary>
        /// Периодическая отправка метрик (вызывается таймером)
        /// </summary>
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

        /// <summary>
        /// Сбор системных метрик
        /// </summary>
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

        /// <summary>
        /// Получение всех процессов системы
        /// </summary>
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

        /// <summary>
        /// Расчет загрузки CPU для конкретного процесса
        /// </summary>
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

        /// <summary>
        /// Получение загрузки оперативной памяти
        /// </summary>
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

        /// <summary>
        /// Получение общего объема памяти в ГБ
        /// </summary>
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

        // ========== ВЫПОЛНЕНИЕ КОМАНД СЕРВЕРА ==========

        /// <summary>
        /// Завершение процесса по ID
        /// </summary>
        static void KillProcessById (int processId)
        {
            try
            {
                var process = Process.GetProcessById(processId);
                string processName = process.ProcessName;

                Console.WriteLine($"Завершение процесса: {processName} (ID: {processId})");

                if (!process.HasExited)
                {
                    try
                    {
                        // Пытаемся завершить красиво для процессов с GUI
                        if (process.MainWindowHandle != IntPtr.Zero)
                        {
                            if (process.CloseMainWindow( ))
                            {
                                Console.WriteLine("Отправлен запрос на закрытие окна...");
                                if (process.WaitForExit(5000))
                                {
                                    Console.WriteLine($"Процесс {processName} (ID: {processId}) завершился корректно");
                                    SendMessage($"CMD_RESULT:Процесс {processName} (ID: {processId}) завершен корректно");
                                    return;
                                }
                            }
                        }
                    }
                    catch { }

                    // Принудительное завершение
                    Console.WriteLine("Принудительное завершение процесса...");
                    process.Kill( );

                    if (process.WaitForExit(10000))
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

        /// <summary>
        /// Завершение процессов по имени
        /// </summary>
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

        /// <summary>
        /// Перезагрузка компьютера
        /// </summary>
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


        /// <summary>
        /// Очистка временных файлов
        /// </summary>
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

        // ========== ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ ==========

        /// <summary>
        /// Проверка, запущена ли программа от имени администратора
        /// </summary>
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

        /// <summary>
        /// Проверка, заблокирован ли файл
        /// </summary>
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

        /// <summary>
        /// Отключение от сервера и освобождение ресурсов
        /// </summary>
        static void Disconnect ()
        {
            _isRunning = false;
            _metricsTimer?.Dispose( );
            _client?.Close( );
        }

       
    }
}