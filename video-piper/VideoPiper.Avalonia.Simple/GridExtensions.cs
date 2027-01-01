using Avalonia.Controls;
using System;

namespace VideoPiper.Avalonia.Simple;

internal static class GridExtensions
{
    public static T WithRow<T>(this T element, int row) where T : Control
    {
        Grid.SetRow(element, row);
        return element;
    }

    public static T WithColumn<T>(this T element, int column) where T : Control
    {
        Grid.SetColumn(element, column);
        return element;
    }
}

/// <summary>
/// Simple IObserver implementation for reactive extensions.
/// </summary>
internal class Observer<T> : IObserver<T>
{
    private readonly Action<T> _onNext;

    public Observer(Action<T> onNext)
    {
        _onNext = onNext;
    }

    public void OnCompleted() { }

    public void OnError(Exception error) { }

    public void OnNext(T value)
    {
        _onNext(value);
    }
}