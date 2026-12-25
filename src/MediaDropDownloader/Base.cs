using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace MediaDropDownloader;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Poner<T>(ref T campo, T valor, [CallerMemberName] string nombre = "")
    {
        if (EqualityComparer<T>.Default.Equals(campo, valor)) return false;
        campo = valor;
        Avisar(nombre);
        return true;
    }

    /// <summary>Con el nombre vacío se vuelven a leer todas las propiedades.</summary>
    protected void Avisar(string nombre = "") => PropertyChanged?.Invoke(this, new(nombre));
}

public sealed class Orden(Action<object?> hacer) : ICommand
{
    public Orden(Action hacer) : this(_ => hacer()) { }
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? p) => true;
    public void Execute(object? p) => hacer(p);
}

/// <summary>Visible si el valor es verdadero, no es nulo o es un texto con algo escrito.</summary>
public sealed class HayAlgo : IValueConverter
{
    public object Convert(object? v, Type t, object? p, CultureInfo c)
    {
        bool si = v switch { bool b => b, string s => s.Length > 0, null => false, _ => true };
        return si != (p is "no") ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>En las pantallas, un texto en el idioma de la aplicación: {b:T 'Descargar'}.</summary>
public sealed class T(string frase) : System.Windows.Markup.MarkupExtension
{
    public override object ProvideValue(IServiceProvider s) => Tr(frase);
}

/// <summary>Un texto con un dato dentro: {Binding Titulo, Converter={b:Con 'Quitar {0}'}}.</summary>
public sealed class Con(string frase) : System.Windows.Markup.MarkupExtension, IValueConverter
{
    public override object ProvideValue(IServiceProvider s) => this;
    public object Convert(object? v, Type t, object? p, CultureInfo c) => Tr(frase, v);
    public object ConvertBack(object? v, Type t, object? p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Reparte los elementos en tantas columnas iguales como quepan, igual que «auto-fit» en el diseño.</summary>
public sealed class Rejilla : Panel
{
    public double MinAncho { get; set; } = 94;
    public double Hueco { get; set; } = 8;
    /// <summary>Deja huecos vacíos en vez de estirar los elementos cuando hay pocos («auto-fill»).</summary>
    public bool Rellenar { get; set; }

    IEnumerable<UIElement> Visibles => InternalChildren.Cast<UIElement>().Where(h => h.Visibility != Visibility.Collapsed);

    (int Columnas, double Ancho) Medidas(double total, int n)
    {
        if (double.IsInfinity(total)) return (Math.Max(1, n), MinAncho);
        int c = Math.Clamp((int)((total + Hueco) / (MinAncho + Hueco)), 1, Rellenar ? int.MaxValue : Math.Max(1, n));
        return (c, Math.Max(0, (total - Hueco * (c - 1)) / c));
    }

    protected override Size MeasureOverride(Size s)
    {
        var hijos = Visibles.ToArray();
        var (c, ancho) = Medidas(s.Width, hijos.Length);
        foreach (var h in hijos) h.Measure(new Size(ancho, double.PositiveInfinity));
        var filas = hijos.Chunk(c).ToArray();
        return new(double.IsInfinity(s.Width) ? c * (ancho + Hueco) - Hueco : s.Width,
            filas.Sum(f => f.Max(h => h.DesiredSize.Height)) + Hueco * Math.Max(0, filas.Length - 1));
    }

    protected override Size ArrangeOverride(Size s)
    {
        var hijos = Visibles.ToArray();
        var (c, ancho) = Medidas(s.Width, hijos.Length);
        double y = 0;
        foreach (var fila in hijos.Chunk(c))
        {
            double alto = fila.Max(h => h.DesiredSize.Height);
            for (int i = 0; i < fila.Length; i++) fila[i].Arrange(new Rect(i * (ancho + Hueco), y, ancho, alto));
            y += alto + Hueco;
        }
        return s;
    }
}
