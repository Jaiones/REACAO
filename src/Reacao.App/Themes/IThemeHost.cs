using Reacao.App.Settings;

namespace Reacao.App.Themes;

/// <summary>Aplica o tema na aplicação. Separado para os view-models não dependerem do Avalonia.</summary>
public interface IThemeHost
{
    void Apply(AppTheme theme);
}

/// <summary>Implementação vazia, para testes sem tela.</summary>
public sealed class NullThemeHost : IThemeHost
{
    public AppTheme? Last { get; private set; }

    public void Apply(AppTheme theme) => Last = theme;
}
