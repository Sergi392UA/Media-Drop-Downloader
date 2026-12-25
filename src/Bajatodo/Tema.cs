using System.Windows;
using Bajatodo.Nucleo;
using Microsoft.Win32;

namespace Bajatodo;

/// <summary>Cambia los colores de toda la aplicación sin reiniciarla.</summary>
static class Tema
{
    static bool? claro;

    public static void Poner(Aspecto a)
    {
        bool quiero = a == Aspecto.Claro || a == Aspecto.Windows && WindowsEnClaro();
        if (quiero == claro) return;
        claro = quiero;
        Application.Current.Resources.MergedDictionaries[0] =
            new ResourceDictionary { Source = new Uri($"/Bajatodo;component/Temas/{(quiero ? "Claro" : "Oscuro")}.xaml", UriKind.Relative) };
    }

    static bool WindowsEnClaro() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 0;
}
