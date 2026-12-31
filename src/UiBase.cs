using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Pacific2027;

/// <summary>Minimal bindable base for the add-on's own panels (kept independent of the core's internal ViewModel).</summary>
public abstract class UiBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public abstract void Refresh();

    protected static ICommand Command(string what, Action action) => new RelayCommand(what, action);

    private sealed class RelayCommand : ICommand
    {
        private readonly string _what;
        private readonly Action _action;
        public RelayCommand(string what, Action action) { _what = what; _action = action; }
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object parameter) => true;
        public void Execute(object parameter)
        {
            try { _action(); }
            catch (Exception ex) { Plugin.Log.LogError($"{_what}: {ex}"); }
        }
    }
}
