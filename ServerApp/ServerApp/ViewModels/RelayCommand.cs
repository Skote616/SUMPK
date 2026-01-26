using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace ServerApp.ViewModels
{
    /// <summary>
    /// Реализация интерфейса ICommand для выполнения команд в MVVM-архитектуре
    /// Позволяет связывать действия UI (кнопки, меню) с методами ViewModel
    /// </summary>
    public class RelayCommand :ICommand
    {
        private readonly Action _execute;           // Действие для выполнения
        private readonly Func<bool> _canExecute;    // Функция проверки возможности выполнения

        /// <summary>
        /// Событие, возникающее при изменении возможности выполнения команды.
        /// </summary>
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        /// <summary>
        /// Конструктор команды
        /// </summary>
        /// <param name="execute">Действие для выполнения</param>
        /// <param name="canExecute">Функция проверки возможности выполнения</param>
        public RelayCommand (Action execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        /// <summary>
        /// Проверяет, может ли команда быть выполнена
        /// </summary>
        /// <param name="parameter">Параметр команды</param>
        /// <returns>True, если команда может быть выполнена</returns>
        public bool CanExecute (object parameter) => _canExecute?.Invoke( ) ?? true;

        /// <summary>
        /// Выполняет команду
        /// </summary>
        /// <param name="parameter">Параметр команды</param>
        public void Execute (object parameter) => _execute( );
    }

    /// <summary>
    /// Обобщенная реализация интерфейса ICommand с поддержкой параметра типа T.
    /// </summary>
    /// <typeparam name="T">Тип параметра команды</typeparam>
    public class RelayCommand<T> :ICommand
    {
        private readonly Action<T> _execute;           // Действие для выполнения с параметром
        private readonly Func<T, bool> _canExecute;    // Функция проверки возможности выполнения с параметром

        /// <summary>
        /// Событие, возникающее при изменении возможности выполнения команды.
        /// </summary>
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        /// <summary>
        /// Конструктор команды с параметром
        /// </summary>
        /// <param name="execute">Действие для выполнения с параметром</param>
        /// <param name="canExecute">Функция проверки возможности выполнения с параметром</param>
        public RelayCommand (Action<T> execute, Func<T, bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        /// <summary>
        /// Проверяет, может ли команда быть выполнена
        /// </summary>
        /// <param name="parameter">Параметр команды типа T</param>
        /// <returns>True, если команда может быть выполнена</returns>
        public bool CanExecute (object parameter) => _canExecute?.Invoke((T) parameter) ?? true;

        /// <summary>
        /// Выполняет команду с параметром
        /// </summary>
        /// <param name="parameter">Параметр команды типа T</param>
        public void Execute (object parameter) => _execute((T) parameter);
    }
}
