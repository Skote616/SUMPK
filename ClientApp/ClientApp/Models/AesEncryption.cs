using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace ClientApp.Models
{
    using System.Security.Cryptography;
    using System.Text;

    /// <summary>
    /// Класс для шифрования и дешифрования данных с использованием алгоритма AES-256
    /// </summary>
    public static class AesEncryption
    {
        // ========== КОНСТАНТЫ ДЛЯ НАСТРОЙКИ ШИФРОВАНИЯ ==========

        /// <summary>
        /// Размер ключа шифрования в битах (256 бит = 32 байта)</summary>
        private const int KeySize = 256;

        /// <summary>Размер вектора инициализации в битах (128 бит = 16 байт)</summary>
        private const int IVSize = 128;

        /// <summary>Размер соли в байтах для генерации ключа (16 байт)</summary>
        private const int SaltSize = 16;

        /// <summary>Количество итераций для PBKDF2 (10000 обеспечивает баланс безопасности и производительности)</summary>
        private const int Iterations = 10000;

        // ========== СЕКРЕТНЫЕ ДАННЫЕ ==========

        /// <summary>
        /// Общий пароль для шифрования
        /// </summary>
        private static readonly string Password = "SUMPK_Secret_Password_2025!@#$%";

        // ========== МЕТОДЫ ШИФРОВАНИЯ ==========

        /// <summary>
        /// Шифрование строки с использованием AES-256
        /// Алгоритм: Генерация соли → создание ключа из пароля → шифрование данных
        /// Формат выходных данных: [СОЛЬ (16 байт)][IV (16 байт)][ЗАШИФРОВАННЫЕ ДАННЫЕ]
        /// </summary>
        /// <param name="plainText">Исходный текст для шифрования</param>
        /// <returns>Массив байт с зашифрованными данными или null при ошибке</returns>
        public static byte [ ] Encrypt (string plainText)
        {
            try
            {
                using (var aes = Aes.Create( ))
                {
                    aes.KeySize = KeySize;
                    aes.Mode = CipherMode.CBC;     
                    aes.Padding = PaddingMode.PKCS7;  
                    var salt = GenerateRandomBytes(SaltSize);
                    var iv = GenerateRandomBytes(IVSize / 8);
                    using (var deriveBytes = new Rfc2898DeriveBytes(Password, salt, Iterations))
                    {
                        aes.Key = deriveBytes.GetBytes(KeySize / 8);
                        aes.IV = iv;
                    }
                    using (var encryptor = aes.CreateEncryptor( ))
                    using (var ms = new MemoryStream( ))
                    {
                        ms.Write(salt, 0, salt.Length);
                        ms.Write(iv, 0, iv.Length);
                        using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
                        using (var sw = new StreamWriter(cs, Encoding.UTF8))
                        {
                            sw.Write(plainText);
                        }

                        return ms.ToArray( );
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Дешифрование массива байтов в строку
        /// </summary>
        /// <param name="cipherText">Массив байт с зашифрованными данными</param>
        /// <returns>Расшифрованный текст или null при ошибке</returns>
        public static string Decrypt (byte [ ] cipherText)
        {
            try
            {
                if (cipherText == null || cipherText.Length < (SaltSize + IVSize / 8))
                    return null;

                using (var aes = Aes.Create( ))
                {
                    aes.KeySize = KeySize;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;

                    using (var ms = new MemoryStream(cipherText))
                    {
                        var salt = new byte [ SaltSize ];
                        var iv = new byte [ IVSize / 8 ];
                        ms.Read(salt, 0, salt.Length);
                        ms.Read(iv, 0, iv.Length);
                        using (var deriveBytes = new Rfc2898DeriveBytes(Password, salt, Iterations))
                        {
                            aes.Key = deriveBytes.GetBytes(KeySize / 8);
                            aes.IV = iv;
                        }
                        using (var decryptor = aes.CreateDecryptor( ))
                        using (var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read))
                        using (var sr = new StreamReader(cs, Encoding.UTF8))
                        {
                            return sr.ReadToEnd( );
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        // ========== ВСПОМОГАТЕЛЬНЫЕ МЕТОДЫ ==========

        /// <summary>
        /// Шифрование строки с последующим кодированием в Base64
        /// </summary>
        /// <param name="plainText">Исходный текст для шифрования</param>
        /// <returns>Base64 строка с зашифрованными данными или null при ошибке</returns>
        public static string EncryptToBase64 (string plainText)
        {
            var encrypted = Encrypt(plainText);
            return encrypted != null ? Convert.ToBase64String(encrypted) : null;
        }

        /// <summary>
        /// Дешифрование Base64 строки
        /// </summary>
        /// <param name="base64Cipher">Base64 строка с зашифрованными данными</param>
        /// <returns>Расшифрованный текст или null при ошибке</returns>
        public static string DecryptFromBase64 (string base64Cipher)
        {
            try
            {
                var cipherText = Convert.FromBase64String(base64Cipher);
                return Decrypt(cipherText);
            }
            catch
            {
                return null;
            }
        }

        // ========== СЛУЖЕБНЫЕ МЕТОДЫ ==========

        /// <summary>
        /// Генерация криптографически безопасных случайных байтов
        /// </summary>
        /// <param name="length">Требуемая длина массива в байтах</param>
        /// <returns>Массив случайных байтов</returns>
        private static byte [ ] GenerateRandomBytes (int length)
        {
            var bytes = new byte [ length ];
            using (var rng = RandomNumberGenerator.Create( ))
            {
                rng.GetBytes(bytes);
            }
            return bytes;
        }
    }
}
