using System.Windows;

namespace WithK.App.Design;

/// <summary>Monta os recursos visuais na ordem em que dependem uns dos outros.</summary>
public static class Theme
{
    /// <param name="resources">Recursos da aplicação.</param>
    /// <param name="highContrast">Usa as cores do modo de alto contraste do Windows.</param>
    /// <param name="animations">Falso quando o usuário desligou as animações do Windows.</param>
    public static void Apply(ResourceDictionary resources, bool highContrast, bool animations)
    {
        ArgumentNullException.ThrowIfNull(resources);
        Add("Tokens");
        if (highContrast)
            Add("HighContrast");
        if (!animations)
        {
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                ["Motion.Fast"] = new Duration(TimeSpan.Zero),
                ["Motion.Normal"] = new Duration(TimeSpan.Zero),
            });
        }
        // Os estilos leem os tokens ao carregar: vêm por último.
        Add("Icons");
        Add("Base");
        Add("Controls");

        void Add(string name) => resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/WithK;component/Design/{name}.xaml", UriKind.Absolute),
        });
    }
}
