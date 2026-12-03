namespace Reacao.Core.Model;

/// <summary>
/// Dados gerais do projeto: obra, cliente, local, responsável técnico, registro profissional, revisão, data e
/// descrição. Vão para o memorial e para o cabeçalho; não entram no cálculo e o solver os ignora. Os textos ficam
/// como o usuário digitou (a data também é texto, no formato que ele escolher).
/// </summary>
public sealed record ProjectInfo
{
    /// <summary>Nome da obra.</summary>
    public string Work { get; init; } = "";

    /// <summary>Cliente.</summary>
    public string Client { get; init; } = "";

    /// <summary>Local da obra.</summary>
    public string Location { get; init; } = "";

    /// <summary>Responsável técnico.</summary>
    public string Engineer { get; init; } = "";

    /// <summary>Registro profissional do responsável (CREA, CAU…).</summary>
    public string Registration { get; init; } = "";

    /// <summary>Revisão do projeto.</summary>
    public string Revision { get; init; } = "";

    /// <summary>Data, como texto.</summary>
    public string Date { get; init; } = "";

    /// <summary>Descrição do projeto.</summary>
    public string Description { get; init; } = "";

    /// <summary>Verdadeiro quando nenhum campo foi preenchido.</summary>
    public bool IsEmpty => this == Empty;

    /// <summary>Dados gerais em branco.</summary>
    public static ProjectInfo Empty { get; } = new();
}
