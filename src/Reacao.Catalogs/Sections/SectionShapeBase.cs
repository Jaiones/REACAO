using System.Globalization;

namespace Reacao.Catalogs.Sections;

/// <summary>Base das seções paramétricas: guarda o nome e calcula as propriedades uma única vez.</summary>
public abstract class SectionShapeBase : ISectionShape
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private readonly string? _customName;
    private SectionProperties? _properties;

    protected SectionShapeBase(string? name) => _customName = name;

    public string Name => _customName ?? DefaultName;

    public SectionProperties Properties => _properties ??= Compute();

    /// <summary>Nome montado a partir das dimensões quando o usuário não informa um.</summary>
    protected abstract string DefaultName { get; }

    protected abstract SectionProperties Compute();

    public override string ToString() => Name;

    /// <summary>Formata uma dimensão com vírgula decimal, sem zeros à direita.</summary>
    protected static string F(double value) => value.ToString("0.######", PtBr);

    protected static double Positive(double value, string name)
    {
        if (!(value > 0) || double.IsInfinity(value))
            throw new ArgumentOutOfRangeException(name, value, "A dimensão deve ser positiva.");
        return value;
    }

    protected static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }
}
