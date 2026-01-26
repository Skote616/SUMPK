using ServerApp.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ServerApp.Models
{
    /// <summary>
    /// Класс, представляющий информацию о процессе
    /// </summary>
    public class ProcessInfo :ViewModelBase
    {
        private int _id;            // Идентификатор процесса
        private string _name;       // Имя процесса
        private double _memoryMB;   // Используемая память в мегабайтах
        private double _cpu;        // Загрузка процессора данным процессом в процентах

        /// <summary>
        /// Идентификатор процесса
        /// </summary>
        public int Id
        {
            get => _id;
            set => SetProperty(ref _id, value);
        }

        /// <summary>
        /// Имя исполняемого файла процесса
        /// </summary>
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        /// <summary>
        /// Объем памяти, используемый процессом
        /// </summary>
        public double MemoryMB
        {
            get => _memoryMB;
            set => SetProperty(ref _memoryMB, value);
        }

        /// <summary>
        /// Загрузка центрального процессора данным процессом в процентах
        /// </summary>
        public double CPU
        {
            get => _cpu;
            set => SetProperty(ref _cpu, value);
        }
    }

}
