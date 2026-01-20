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
        private string _name;
        private string _ip;
        private string _status = "Отключен";
        private double _cpu;
        private double _ram;
        private int _processCount;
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

        public ObservableCollection<ProcessInfo> Processes
        {
            get => _processes;
            set => SetProperty(ref _processes, value);
        }

        // Эти свойства не используются в привязках, но нужны для работы
        public TcpClient Client { get; set; }
        public StreamWriter Writer { get; set; }
    }
}
