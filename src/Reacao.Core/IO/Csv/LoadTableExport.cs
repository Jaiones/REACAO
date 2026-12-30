using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

public static partial class LoadTableCsv
{
    /// <summary>Cabeçalho da tabela de cargas que <see cref="Export"/> escreve e <see cref="Import"/> lê.</summary>
    public const string Header = "caso;natureza;tipo;alvo;direcao;valor;valor2;posicao;posicao2;projetada";

    private static readonly CultureInfo Decimal = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>
    /// Escreve as cargas dos casos na tabela que <see cref="Import"/> lê de volta (roteiro 6.3): ponto e vírgula, decimal
    /// com vírgula. Carga nodal e recalque com várias componentes viram uma linha por componente não nula; temperatura de
    /// barra, uma linha por parte (uniforme e gradientes). As cargas que a tabela não tem (força e borda de casca e sólidos) ficam fora e são contadas em <paramref name="skipped"/>. O peso próprio do caso vira uma linha
    /// <c>peso-proprio</c> (valor = fator) e o caso que ficaria sem linha nenhuma, uma linha <c>caso</c>, para que a
    /// volta traga todos os casos.
    /// </summary>
    public static string Export(IEnumerable<LoadCase> cases, out int skipped)
    {
        ArgumentNullException.ThrowIfNull(cases);
        var sb = new StringBuilder(Header).Append('\n');
        skipped = 0;
        foreach (var c in cases)
        {
            var nature = NatureText(c.Nature);
            var start = sb.Length;
            void Mark(string type, double value) =>
                sb.Append(Text(c.Name)).Append(';').Append(nature).Append(';').Append(type).Append(";;;").Append(N(value)).Append(";;;;\n");
            if (c.IncludeSelfWeight)
                Mark("peso-proprio", c.SelfWeightFactor);
            void Row(string type, int target, string direction, double value, double? value2 = null, double? position = null,
                double? position2 = null, bool projected = false) =>
                sb.Append(Text(c.Name)).Append(';').Append(nature).Append(';').Append(type).Append(';').Append(target).Append(';')
                    .Append(direction).Append(';').Append(N(value)).Append(';').Append(N(value2)).Append(';').Append(N(position))
                    .Append(';').Append(N(position2)).Append(';').Append(projected ? "sim" : "").Append('\n');

            string[] forces = ["FX", "FY", "FZ", "MX", "MY", "MZ"];
            foreach (var l in c.NodalLoads)
            {
                double[] v = [l.Fx, l.Fy, l.Fz, l.Mx, l.My, l.Mz];
                for (var i = 0; i < 6; i++)
                    if (v[i] != 0)
                        Row("nodal", l.Node.Id, forces[i], v[i]);
            }

            foreach (var l in c.UniformLoads)
                Row("uniforme", l.Member.Id, Direction(l.Direction), l.Value, projected: l.Projected);
            foreach (var l in c.DistributedLoads)
                Row("distribuida", l.Member.Id, Direction(l.Direction), l.StartValue, l.EndValue, l.StartPosition, l.EndPosition, l.Projected);
            foreach (var l in c.PointLoads)
                Row("pontual", l.Member.Id, Direction(l.Direction), l.Value, position: l.Position);
            foreach (var l in c.PointMoments)
                Row("momento", l.Member.Id, Direction(l.Direction), l.Value, position: l.Position);
            foreach (var l in c.DistributedMoments)
                Row("momento-distribuido", l.Member.Id, Direction(l.Direction), l.StartValue, l.EndValue, l.StartPosition, l.EndPosition);
            foreach (var l in c.TemperatureLoads)
            {
                if (l.Uniform != 0 || l.UniformAtEnd is not null)
                    Row("temperatura", l.Member.Id, "U", l.Uniform, l.UniformAtEnd);
                if (l.GradientY != 0)
                    Row("temperatura", l.Member.Id, "GY", l.GradientY);
                if (l.GradientZ != 0)
                    Row("temperatura", l.Member.Id, "GZ", l.GradientZ);
            }

            foreach (var l in c.Elongations)
                Row("alongamento", l.Member.Id, "", l.Value);
            string[] dofs = ["UX", "UY", "UZ", "RX", "RY", "RZ"];
            foreach (var l in c.SupportDisplacements)
            {
                for (var i = 0; i < 6; i++)
                    if (l.Values[i] != 0)
                        Row("recalque", l.Node.Id, dofs[i], l.Values[i]);
            }

            foreach (var l in c.ShellPressures)
                Row("pressao-casca", l.Shell.Id, l.Direction switch
                {
                    ShellLoadDirection.GlobalX => "X",
                    ShellLoadDirection.GlobalY => "Y",
                    ShellLoadDirection.GlobalZ => "Z",
                    _ => "LZ",
                }, l.Value);
            foreach (var l in c.ShellTemperatures)
            {
                if (l.Uniform != 0)
                    Row("temperatura-casca", l.Shell.Id, "U", l.Uniform);
                if (l.Gradient != 0)
                    Row("temperatura-casca", l.Shell.Id, "G", l.Gradient);
            }

            foreach (var l in c.PlatePressures.Where(l => l.Gradient is null))
                Row("pressao-placa", l.Plate, l.Direction switch
                {
                    ShellLoadDirection.GlobalX => "X",
                    ShellLoadDirection.GlobalY => "Y",
                    ShellLoadDirection.GlobalZ => "Z",
                    _ => "LZ",
                }, l.Value);
            foreach (var l in c.PanelLoads)
                Row("pano", l.Panel, Direction(l.Direction), l.Value);

            skipped += c.ShellPointLoads.Count + c.ShellEdgeLoads.Count + c.SolidFaceLoads.Count + c.SolidTemperatures.Count
                + c.SolidPressures.Count + c.PlateLineLoads.Count + c.StairLoads.Count + c.PlatePressures.Count(l => l.Gradient is not null);
            if (sb.Length == start)
                Mark("caso", 0);
        }

        return sb.ToString();
    }

    internal static string N(double? v) => v is { } x ? x.ToString("R", Decimal) : "";

    internal static string Text(string t) => t.IndexOfAny([';', '"', '\n']) >= 0 ? '"' + t.Replace("\"", "\"\"") + '"' : t;

    private static string Direction(LoadDirection d) => d switch
    {
        LoadDirection.GlobalX => "X",
        LoadDirection.GlobalY => "Y",
        LoadDirection.GlobalZ => "Z",
        LoadDirection.LocalX => "LX",
        LoadDirection.LocalY => "LY",
        _ => "LZ",
    };

    private static string NatureText(LoadNature n) => n switch
    {
        LoadNature.Permanent => "permanente",
        LoadNature.Variable => "variavel",
        LoadNature.Wind => "vento",
        LoadNature.Temperature => "temperatura",
        LoadNature.Exceptional => "excepcional",
        LoadNature.Seismic => "sismo",
        _ => "",
    };
}
