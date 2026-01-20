using ServerApp.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ServerApp.Models
{
    public class ProcessInfo :ViewModelBase
    {
        private int _id;
        private string _name;
        private double _memoryMB;
        private double _cpu;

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

        public double MemoryMB
        {
            get => _memoryMB;
            set => SetProperty(ref _memoryMB, value);
        }

        public double CPU
        {
            get => _cpu;
            set => SetProperty(ref _cpu, value);
        }
    }
}
