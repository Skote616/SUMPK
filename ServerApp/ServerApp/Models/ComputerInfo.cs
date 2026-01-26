using ServerApp.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace ServerApp.Models
{
    public class ComputerInfo :ViewModelBase
    {
        // Приватные поля для хранения данных с поддержкой уведомлений об изменениях

        private string _name;               // Имя компьютера
        private string _ip;                 // IP-адрес компьютера
        private string _status = "Ожидание"; // Текущий статус компьютера
        private double _cpu;                // Загрузка процессора в процентах
        private double _ram;                // Использование оперативной памяти в процентах
        private int _processCount;          // Количество запущенных процессов
        private DateTime _lastUpdate;       // Время последнего обновления данных
        private string _uptime = "0:00:00"; // Время работы системы в формате чч:мм:сс
        private string _additionalInfo;     // Дополнительная информация о системе
        private ObservableCollection<ProcessInfo> _processes = new ObservableCollection<ProcessInfo>( ); // Коллекция запущенных процессов

        /// <summary>
        /// Имя компьютера
        /// </summary>
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        /// <summary>
        /// IP-адрес компьютера в сети
        /// </summary>
        public string IP
        {
            get => _ip;
            set => SetProperty(ref _ip, value);
        }

        /// <summary>
        /// Текущий статус компьютера
        /// </summary>
        public string Status
        {
            get => _status;
            set => SetProperty(ref _status, value);
        }

        /// <summary>
        /// Загрузка центрального процессора в процентах 
        /// </summary>
        public double CPU
        {
            get => _cpu;
            set => SetProperty(ref _cpu, value);
        }

        /// <summary>
        /// Использование оперативной памяти в процентах
        /// </summary>
        public double RAM
        {
            get => _ram;
            set => SetProperty(ref _ram, value);
        }

        /// <summary>
        /// Количество запущенных процессов на компьютере
        /// </summary>
        public int ProcessCount
        {
            get => _processCount;
            set => SetProperty(ref _processCount, value);
        }

        /// <summary>
        /// Время последнего обновления информации о компьютере
        /// </summary>
        public DateTime LastUpdate
        {
            get => _lastUpdate;
            set => SetProperty(ref _lastUpdate, value);
        }

        /// <summary>
        /// Время непрерывной работы системы
        /// </summary>
        public string Uptime
        {
            get => _uptime;
            set => SetProperty(ref _uptime, value);
        }

        /// <summary>
        /// Дополнительная информация о системе
        /// </summary>
        public string AdditionalInfo
        {
            get => _additionalInfo;
            set => SetProperty(ref _additionalInfo, value);
        }

        /// <summary>
        /// Коллекция запущенных процессов на компьютере.
        /// </summary>
        public ObservableCollection<ProcessInfo> Processes
        {
            get => _processes;
            set => SetProperty(ref _processes, value);
        }

        /// <summary>
        /// Поток для записи данных на клиент
        /// </summary>
        public StreamWriter Writer { get; set; }
    }
}

