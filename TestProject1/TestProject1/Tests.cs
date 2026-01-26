using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Infrastructure;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace TestProject1
{
    public class NetworkPacketTests
    {
        [Fact]
        public void NetworkPacket_CorrectlySerializesSystemMetrics ()
        {
            // Arrange
            var metrics = new SystemMetrics
            {
                CpuUsage = 45.7,
                MemoryUsage = 68.2,
                ProcessesCount = 52,
                MachineName = "WS-001",
                Timestamp = DateTime.UtcNow
            };

            // Act
            var packet = NetworkPacketFactory.CreateMetricsPacket(metrics);
            var serialized = packet.SerializeToJson( );

            // Assert
            Assert.NotNull(serialized);
            Assert.Contains("CpuUsage", serialized);
            Assert.Contains("45.7", serialized);
            Assert.Contains("MemoryUsage", serialized);
            Assert.Contains("68.2", serialized);
            Assert.True(packet.IsValid);
        }

        [Theory]
        [InlineData(0.0, 0.0, 1)]
        [InlineData(100.0, 100.0, 250)]
        [InlineData(50.5, 75.3, 87)]
        public void NetworkPacket_HandlesDifferentMetricValues (double cpu, double memory, int processes)
        {
            // Arrange
            var metrics = new SystemMetrics
            {
                CpuUsage = cpu,
                MemoryUsage = memory,
                ProcessesCount = processes
            };

            // Act
            var packet = NetworkPacketFactory.CreateMetricsPacket(metrics);

            // Assert
            Assert.Equal(cpu, packet.Metrics.CpuUsage);
            Assert.Equal(memory, packet.Metrics.MemoryUsage);
            Assert.Equal(processes, packet.Metrics.ProcessesCount);
        }

        [Fact]
        public void NetworkPacket_DetectsInvalidMetrics ()
        {
            // Arrange
            var metrics = new SystemMetrics
            {
                CpuUsage = 150.0, // Invalid: > 100%
                MemoryUsage = -10.0, // Invalid: < 0%
                ProcessesCount = -5 // Invalid: negative
            };

            // Act
            var packet = NetworkPacketFactory.CreateMetricsPacket(metrics);

            // Assert
            Assert.False(packet.IsValid);
        }
    }

    public class ClientDataParserTests
    {
        [Fact]
        public void ClientDataParser_HandlesMissingFields ()
        {
            // Arrange
            string jsonData = @"{
                ""ClientId"": ""WS-002""
                // Status field is missing
            }";

            // Act
            var result = ClientDataParser.TryParse(jsonData, out var clientInfo);

            // Assert
            Assert.False(result);
            Assert.Null(clientInfo);
        }

        [Fact]
        public void ClientDataParser_HandlesMalformedJson ()
        {
            // Arrange
            string jsonData = "{ invalid json string }";

            // Act
            var result = ClientDataParser.TryParse(jsonData, out var clientInfo);

            // Assert
            Assert.False(result);
            Assert.Null(clientInfo);
        }
    }

    public class CommandValidatorTests
    {
        [Theory]
        [InlineData("TerminateProcess:explorer.exe", true)]
        [InlineData("Reboot", true)]
        [InlineData("ClearTemp", true)]
        [InlineData("RequestHelp", true)]
        [InlineData("TerminateProcess:", false)] // Missing process name
        [InlineData("InvalidCommand", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("TerminateProcess:system32", false)] // Restricted process
        [InlineData("TerminateProcess:csrss.exe", false)] // Critical system process
        public void CommandValidator_ValidatesCommandsCorrectly (string command, bool expectedResult)
        {
            // Act
            bool isValid = CommandValidator.Validate(command);

            // Assert
            Assert.Equal(expectedResult, isValid);
        }

        [Fact]
        public void CommandValidator_ExtractsProcessNameCorrectly ()
        {
            // Arrange
            string command = "TerminateProcess:notepad.exe";

            // Act
            bool isValid = CommandValidator.Validate(command);
            string processName = CommandValidator.ExtractProcessName(command);

            // Assert
            Assert.True(isValid);
            Assert.Equal("notepad.exe", processName);
        }
    }

    public class EncryptionServiceTests
    {
        [Fact]
        public void AesEncryption_EncryptsAndDecryptsCorrectly ()
        {
            // Arrange
            string originalText = "Critical system metric data: CPU=45%, RAM=68%";
            var key = EncryptionService.GenerateSecureKey( );
            var iv = EncryptionService.GenerateIV( );

            // Act
            string encrypted = EncryptionService.Encrypt(originalText, key, iv);
            string decrypted = EncryptionService.Decrypt(encrypted, key, iv);

            // Assert
            Assert.NotEqual(originalText, encrypted);
            Assert.Equal(originalText, decrypted);
            Assert.True(encrypted.Length > originalText.Length);
        }

        [Fact]
        public void AesEncryption_FailsWithWrongKey ()
        {
            // Arrange
            string originalText = "Test data";
            var correctKey = EncryptionService.GenerateSecureKey( );
            var wrongKey = EncryptionService.GenerateSecureKey( ); // Different key
            var iv = EncryptionService.GenerateIV( );

            // Act
            string encrypted = EncryptionService.Encrypt(originalText, correctKey, iv);

            // Assert
            Assert.Throws<CryptographicException>(() =>
                EncryptionService.Decrypt(encrypted, wrongKey, iv));
        }

        [Theory]
        [InlineData("")]
        [InlineData("Short")]
        [InlineData("Very long message with multiple sentences and special characters: @#$%^&*()!")]
        public void AesEncryption_HandlesDifferentTextLengths (string text)
        {
            // Arrange
            var key = EncryptionService.GenerateSecureKey( );
            var iv = EncryptionService.GenerateIV( );

            // Act
            string encrypted = EncryptionService.Encrypt(text, key, iv);
            string decrypted = EncryptionService.Decrypt(encrypted, key, iv);

            // Assert
            Assert.Equal(text, decrypted);
        }
    }

    public class SystemMetricsCollectorTests
    {
        [Fact]
        public void MetricsCollector_ReturnsValidCpuUsage ()
        {
            // Arrange
            var collector = new SystemMetricsCollector( );

            // Act
            var metrics = collector.CollectMetrics( );

            // Assert
            Assert.InRange(metrics.CpuUsage, 0.0, 100.0);
            Assert.InRange(metrics.MemoryUsage, 0.0, 100.0);
            Assert.True(metrics.ProcessesCount > 0);
            Assert.NotNull(metrics.MachineName);
            Assert.NotEmpty(metrics.MachineName);
        }

        [Fact]
        public void MetricsCollector_ReturnsProcessList ()
        {
            // Arrange
            var collector = new SystemMetricsCollector( );

            // Act
            var processList = collector.GetRunningProcesses( );

            // Assert
            Assert.NotNull(processList);
            Assert.NotEmpty(processList);
            Assert.Contains(processList, p => p.ProcessName.Contains("svchost") ||
                                              p.ProcessName.Contains("explorer"));
        }

        [Fact]
        public void MetricsCollector_HandlesHighLoadConditions ()
        {
            // Arrange
            var collector = new SystemMetricsCollector( );

            // Simulate multiple rapid collections
            var tasks = new List<Task<SystemMetrics>>( );
            for (int i = 0; i < 100; i++)
            {
                tasks.Add(Task.Run(() => collector.CollectMetrics( )));
            }

            // Act
            Task.WaitAll(tasks.ToArray( ));
            var results = tasks.Select(t => t.Result).ToList( );

            // Assert
            Assert.All(results, m => Assert.InRange(m.CpuUsage, 0.0, 100.0));
            Assert.All(results, m => Assert.InRange(m.MemoryUsage, 0.0, 100.0));
        }
    }

    public class ConnectionManagerTests
    {
        [Fact]
        public async Task ConnectionManager_ReconnectsAfterFailure ()
        {
            // Arrange
            var manager = new ConnectionManager( );
            int reconnectionAttempts = 0;
            bool connectionRestored = false;

            manager.OnReconnect += () => reconnectionAttempts++;
            manager.OnConnectionRestored += () => connectionRestored = true;

            // Act
            await manager.SimulateConnectionLoss( );
            await Task.Delay(2000); // Wait for reconnection attempts

            // Assert
            Assert.True(reconnectionAttempts >= 1);
            Assert.True(connectionRestored);
            Assert.True(manager.IsConnected);
        }

        [Fact]
        public void ConnectionManager_ValidatesIPAddress ()
        {
            // Arrange
            var validIPs = new [ ] { "192.168.1.1", "10.0.0.1", "172.16.0.1" };
            var invalidIPs = new [ ] { "256.256.256.256", "invalid", "192.168.1.999" };

            // Assert for valid IPs
            Assert.All(validIPs, ip => Assert.True(ConnectionManager.IsValidIPAddress(ip)));

            // Assert for invalid IPs
            Assert.All(invalidIPs, ip => Assert.False(ConnectionManager.IsValidIPAddress(ip)));
        }
    }

    public class HelpRequestManagerTests
    {
        [Fact]
        public void HelpRequestManager_ProcessesRequestCorrectly ()
        {
            // Arrange
            var manager = new HelpRequestManager( );
            bool requestReceived = false;

            manager.OnHelpRequest += (clientId) => requestReceived = true;

            // Act
            manager.ProcessRequest("WS-001", "User needs assistance with application");

            // Assert
            Assert.True(requestReceived);
            Assert.Contains("WS-001", manager.PendingRequests);
        }

        [Fact]
        public void HelpRequestManager_TracksRequestHistory ()
        {
            // Arrange
            var manager = new HelpRequestManager( );

            // Act
            for (int i = 0; i < 5; i++)
            {
                manager.ProcessRequest($"WS-{i:00}", $"Request #{i}");
            }

            // Assert
            Assert.Equal(5, manager.TotalRequests);
            Assert.Equal(5, manager.RequestHistory.Count);
        }
    }

    // Mock classes for testing
    public class SystemMetrics
    {
        public double CpuUsage { get; set; }
        public double MemoryUsage { get; set; }
        public int ProcessesCount { get; set; }
        public string MachineName { get; set; }
        public DateTime Timestamp { get; set; }
    }

    public enum ClientStatus { Online, Offline, Error }

    public class ClientInfo
    {
        public string ClientId { get; set; }
        public ClientStatus Status { get; set; }
        public string IpAddress { get; set; }
    }

    // Stub implementations for testing
    public static class NetworkPacketFactory
    {
        public static NetworkPacket CreateMetricsPacket (SystemMetrics metrics)
        {
            return new NetworkPacket { Metrics = metrics, IsValid = ValidateMetrics(metrics) };
        }

        private static bool ValidateMetrics (SystemMetrics metrics)
        {
            return metrics.CpuUsage >= 0 && metrics.CpuUsage <= 100 &&
                   metrics.MemoryUsage >= 0 && metrics.MemoryUsage <= 100 &&
                   metrics.ProcessesCount >= 0;
        }
    }

    public class NetworkPacket
    {
        public SystemMetrics Metrics { get; set; }
        public bool IsValid { get; set; }

        public string SerializeToJson ()
        {
            return JsonSerializer.Serialize(Metrics);
        }
    }

    public static class ClientDataParser
    {
        public static bool TryParse (string json, out ClientInfo clientInfo)
        {
            clientInfo = null;
            try
            {
                clientInfo = JsonSerializer.Deserialize<ClientInfo>(json);
                return clientInfo != null && !string.IsNullOrEmpty(clientInfo.ClientId);
            }
            catch
            {
                return false;
            }
        }
    }

    public static class CommandValidator
    {
        private static readonly HashSet<string> RestrictedProcesses = new( )
        {
            "csrss.exe", "smss.exe", "wininit.exe", "services.exe",
            "lsass.exe", "svchost.exe", "system", "system32"
        };

        public static bool Validate (string command)
        {
            if (string.IsNullOrEmpty(command))
                return false;

            var parts = command.Split(':');
            var action = parts [ 0 ];

            return action switch
            {
                "TerminateProcess" => ValidateTerminateProcess(parts),
                "Reboot" => true,
                "ClearTemp" => true,
                "RequestHelp" => true,
                _ => false
            };
        }

        private static bool ValidateTerminateProcess (string [ ] parts)
        {
            if (parts.Length != 2 || string.IsNullOrEmpty(parts [ 1 ]))
                return false;

            var processName = parts [ 1 ].ToLower( );
            return !RestrictedProcesses.Contains(processName);
        }

        public static string ExtractProcessName (string command)
        {
            return command.Split(':') [ 1 ];
        }
    }

    public static class EncryptionService
    {
        public static byte [ ] GenerateSecureKey ()
        {
            using var aes = Aes.Create( );
            aes.KeySize = 256;
            aes.GenerateKey( );
            return aes.Key;
        }

        public static byte [ ] GenerateIV ()
        {
            using var aes = Aes.Create( );
            aes.GenerateIV( );
            return aes.IV;
        }

        public static string Encrypt (string plainText, byte [ ] key, byte [ ] iv)
        {
            using var aes = Aes.Create( );
            aes.Key = key;
            aes.IV = iv;

            using var encryptor = aes.CreateEncryptor( );
            using var ms = new MemoryStream( );
            using var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write);
            using var sw = new StreamWriter(cs);

            sw.Write(plainText);
            sw.Close( );

            return Convert.ToBase64String(ms.ToArray( ));
        }

        public static string Decrypt (string cipherText, byte [ ] key, byte [ ] iv)
        {
            using var aes = Aes.Create( );
            aes.Key = key;
            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor( );
            using var ms = new MemoryStream(Convert.FromBase64String(cipherText));
            using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
            using var sr = new StreamReader(cs);

            return sr.ReadToEnd( );
        }
    }

    public class SystemMetricsCollector
    {
        private readonly Random _random = new( );

        public SystemMetrics CollectMetrics ()
        {
            return new SystemMetrics
            {
                CpuUsage = Math.Round(_random.NextDouble( ) * 100, 1),
                MemoryUsage = Math.Round(_random.NextDouble( ) * 100, 1),
                ProcessesCount = Process.GetProcesses( ).Length,
                MachineName = Environment.MachineName,
                Timestamp = DateTime.UtcNow
            };
        }

        public List<ProcessInfo> GetRunningProcesses ()
        {
            return Process.GetProcesses( )
                .Take(20) // Limit for testing
                .Select(p => new ProcessInfo
                {
                    ProcessName = p.ProcessName,
                    Id = p.Id,
                    MemoryUsage = p.WorkingSet64 / 1024 / 1024 // MB
                })
                .ToList( );
        }
    }

    public class ProcessInfo
    {
        public string ProcessName { get; set; }
        public int Id { get; set; }
        public long MemoryUsage { get; set; }
    }

    public class ConnectionManager
    {
        public bool IsConnected { get; private set; } = true;
        public event Action OnReconnect;
        public event Action OnConnected;
        public event Action OnConnectionRestored;

        public async Task SimulateConnectionLoss ()
        {
            IsConnected = false;
            await Task.Delay(500);

            // Simulate reconnection attempts
            for (int i = 0; i < 3; i++)
            {
                OnReconnect?.Invoke( );
                await Task.Delay(300);
            }

            IsConnected = true;
            OnConnectionRestored?.Invoke( );
        }

        public static bool IsValidIPAddress (string ip)
        {
            return IPAddress.TryParse(ip, out _);
        }
    }

    public class MockServer
    {
        public int ConnectedClients { get; private set; }
    }

    public class HelpRequestManager
    {
        public List<string> PendingRequests { get; } = new( );
        public List<HelpRequest> RequestHistory { get; } = new( );
        public int TotalRequests => RequestHistory.Count;
        public event Action<string> OnHelpRequest;

        public void ProcessRequest (string clientId, string message)
        {
            var request = new HelpRequest
            {
                ClientId = clientId,
                Message = message,
                Timestamp = DateTime.UtcNow
            };

            PendingRequests.Add(clientId);
            RequestHistory.Add(request);
            OnHelpRequest?.Invoke(clientId);
        }
    }

    public class HelpRequest
    {
        public string ClientId { get; set; }
        public string Message { get; set; }
        public DateTime Timestamp { get; set; }
    }
}