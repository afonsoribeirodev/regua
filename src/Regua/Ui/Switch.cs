using System.Windows;
using System.Windows.Controls.Primitives;

namespace Regua.Ui;

/// <summary>
/// Interruptor que avisa sempre que a pessoa o muda, incluindo com leitores de ecrã
/// (que não disparam o evento Click normal), mas nunca quando é a app a mudá-lo.
/// </summary>
public sealed class Switch : ToggleButton
{
    public event RoutedEventHandler? Toggled;

    protected override void OnToggle()
    {
        base.OnToggle();
        Toggled?.Invoke(this, new RoutedEventArgs());
    }
}
