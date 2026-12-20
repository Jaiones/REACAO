namespace Reacao.App.Commands;

// Preferência da vista OpenGL (ADR 0020, decisão 2), em arquivo próprio.
public partial interface IShellActions
{
    /// <summary>Liga ou desliga o desenho das vistas pela placa de vídeo.</summary>
    void ToggleOpenGl() { }

    /// <summary>Estado da preferência, já traduzido ("ligada" ou "desligada").</summary>
    string? OpenGlDetail => null;
}
