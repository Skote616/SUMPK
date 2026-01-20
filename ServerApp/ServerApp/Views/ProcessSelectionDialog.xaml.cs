using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace ServerApp.Views
{
    /// <summary>
    /// Логика взаимодействия для ProcessSelectionDialog.xaml
    /// </summary>
    public partial class ProcessSelectionDialog :Window
    {
        public string SelectedProcess { get; private set; }

        public ProcessSelectionDialog ()
        {
            InitializeComponent( );

            // Заполняем список популярными процессами для примера
            var processes = new [ ]
            {
                new { Name = "explorer.exe" },
                new { Name = "chrome.exe" },
                new { Name = "firefox.exe" },
                new { Name = "msedge.exe" },
                new { Name = "winword.exe" },
                new { Name = "excel.exe" },
                new { Name = "powerpnt.exe" },
                new { Name = "notepad.exe" },
                new { Name = "calc.exe" }
            };

            ProcessListView.ItemsSource = processes;
        }

        private void SelectButton_Click (object sender, RoutedEventArgs e)
        {
            if (ProcessListView.SelectedItem != null)
            {
                dynamic selected = ProcessListView.SelectedItem;
                SelectedProcess = selected.Name;
                DialogResult = true;
            }
            else
            {
                MessageBox.Show("Выберите процесс из списка", "Внимание",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CancelButton_Click (object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
