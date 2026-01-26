using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ServerApp.Models
{
    /// <summary>
    /// Класс для хранения системных метрик компьютера
    /// </summary>
    public class SystemMetrics
    {
        /// <summary>
        /// Общая загрузка процессора в процентах
        /// </summary>
        public double CPU { get; set; }

        /// <summary>
        /// Использование оперативной памяти в процентах
        /// </summary>
        public double RAM { get; set; }

        /// <summary>
        /// Общее количество запущенных процессов
        /// </summary>
        public int ProcessCount { get; set; }

        /// <summary>
        /// Список информации о запущенных процессах
        /// </summary>
        public List<ProcessInfo> Processes { get; set; } = new List<ProcessInfo>( );
    }
}
