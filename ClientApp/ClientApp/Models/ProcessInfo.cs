using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ClientApp.Models
{
    /// <summary>
    /// Класс, представляющий информацию о процессе
    /// </summary>
    public class ProcessInfo
    {
        public int Id { get; set; } // Идентификатор процесса
        public string Name { get; set; } // Имя процесса
        public double CPU { get; set; }  // Загрузка процессора данным процессом в процентах
        public double MemoryMB { get; set; } // Используемая память в мегабайтах
    }
}
