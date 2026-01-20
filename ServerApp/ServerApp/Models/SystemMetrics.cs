using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ServerApp.Models
{
    public class SystemMetrics
    {
        public double CPU { get; set; }
        public double RAM { get; set; }
        public int ProcessCount { get; set; }
        public List<ProcessInfo> Processes { get; set; } = new List<ProcessInfo>( );
    }
}
