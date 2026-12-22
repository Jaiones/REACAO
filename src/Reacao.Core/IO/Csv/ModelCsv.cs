using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>Resultado da leitura de um modelo em CSV: o modelo montado (nulo havendo erro) e os erros por linha.</summary>
public sealed record ModelCsvImport(StructuralModel? Model, IReadOnlyList<LoadTableError> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>
/// Modelo de barras em CSV para planilha, ida e volta (roteiro 6.3): materiais, seções, nós, barras, apoios e cargas,
/// cada tabela depois de uma linha de título que começa com <c>#</c>. Ponto e vírgula e decimal com vírgula, como o
/// Excel em português abre; a tabela de cargas é a do <see cref="LoadTableCsv"/>. Unidades do núcleo (m, kN, kN/m²) e
/// sinais de <c>docs/convencoes.md</c>.
/// <para>Leva o fio e as propriedades que a análise usa: a seção vai pelas propriedades (área, inércias, torção, áreas de
/// cisalhamento) e perde a referência ao catálogo, a não ser que quem lê passe <c>sections</c>. Ficam fora
/// excentricidades, mísulas, critérios de projeto, cascas, placas, panos, cargas de casca/placa/pano e combinações;
/// o arquivo .reacao guarda tudo. Liberações e molas nas pontas das barras, tirantes/escoras e peso próprio dos casos vão.</para>
/// </summary>
public static class ModelCsv
{
    private const string Materials = "# Materiais (kN/m², kN/m³, 1/°C, t/m³)";
    private const string Sections = "# Seções (m², m⁴)";
    private const string Nodes = "# Nós (m)";
    private const string Members = "# Barras";
    private const string Supports = "# Apoios (1 = restrito; molas em kN/m e kN·m/rad)";
    private const string Loads = "# Cargas";

    private static readonly string[] Titles = [Materials, Sections, Nodes, Members, Supports, Loads];

    private static string N(double v) => LoadTableCsv.N(v);

    private static string T(string t) => LoadTableCsv.Text(t);

    // Ligação da ponta: vazio = rígida; senão Fx/Fy/Fz/Mx/My/Mz com r = rígido e número = mola (0 = liberado).
    private static string Ends(EndConnection e) =>
        e == EndConnection.Rigid ? "" : string.Join('/', e.Stiffnesses.Select(k => double.IsPositiveInfinity(k) ? "r" : N(k)));

    private static EndConnection EndsOf(string text)
    {
        if (text.Length == 0)
            return EndConnection.Rigid;
        var parts = text.Split('/');
        if (parts.Length != 6)
            throw new FormatException($"Ligação \"{text}\" precisa de seis valores separados por / (r = rígido, 0 = liberado).");
        var k = parts.Select(p => p.Trim() is "r" or "R" ? EndConnection.RigidStiffness : LoadTableCsv.ParseNumber(p.Trim(), "ligacao", ';')).ToArray();
        if (k.Any(x => x < 0))
            throw new FormatException($"Ligação \"{text}\" com rigidez negativa.");
        return new EndConnection(k[0], k[1], k[2], k[3], k[4], k[5]);
    }

    private static string Limit(AxialLimit l) => l switch
    {
        AxialLimit.TensionOnly => "tracao",
        AxialLimit.CompressionOnly => "compressao",
        _ => "",
    };

    public static string Write(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var sb = new StringBuilder();
        sb.Append(Materials).Append("\nmaterial;e;g;peso;dilatacao;densidade\n");
        foreach (var m in model.Members.Select(b => b.Material).Distinct())
            sb.Append($"{T(m.Name)};{N(m.ElasticModulus)};{N(m.ShearModulus)};{N(m.UnitWeight)};{N(m.ThermalExpansion)};{N(m.MassDensity)}\n");
        sb.Append(Sections).Append("\nsecao;area;iy;iz;j;ay;az\n");
        foreach (var s in model.Members.Select(b => b.Section).Distinct())
            sb.Append($"{T(s.Name)};{N(s.Area)};{N(s.InertiaY)};{N(s.InertiaZ)};{N(s.TorsionConstant)};{N(s.ShearAreaY)};{N(s.ShearAreaZ)}\n");
        sb.Append(Nodes).Append("\nno;x;y;z\n");
        foreach (var n in model.Nodes)
            sb.Append($"{n.Id};{N(n.X)};{N(n.Y)};{N(n.Z)}\n");
        sb.Append(Members).Append("\nbarra;no_inicial;no_final;secao;material;tipo;rotacao;limite;ligacao_inicio;ligacao_fim\n");
        foreach (var b in model.Members)
            sb.Append($"{b.Id};{b.Start.Id};{b.End.Id};{T(b.Section.Name)};{T(b.Material.Name)};{(b.Behavior == MemberBehavior.Truss ? "trelica" : "portico")};{N(b.RollAngle)};{Limit(b.AxialLimit)};{Ends(b.ConnectionAtStart)};{Ends(b.ConnectionAtEnd)}\n");
        sb.Append(Supports).Append("\nno;ux;uy;uz;rx;ry;rz;kux;kuy;kuz;krx;kry;krz\n");
        foreach (var s in model.Supports)
            sb.Append(s.Node.Id).Append(';').Append(string.Join(';', s.Fixes.Select(f => f ? "1" : "0")))
                .Append(';').Append(string.Join(';', s.Springs.Select(N))).Append('\n');
        sb.Append(Loads).Append('\n').Append(LoadTableCsv.Export(model.LoadCases, out var skipped, shells: false));
        if (skipped > 0)
            sb.Append($"# {skipped} carga(s) de casca, sólido, placa ou pano ficaram fora: a tabela não as tem.\n");
        return sb.ToString();
    }

    /// <summary>
    /// Monta um modelo novo a partir do CSV de <see cref="Write"/>. Tudo ou nada: havendo erro em qualquer linha, o modelo
    /// é nulo. <paramref name="sections"/> e <paramref name="materials"/> podem trocar uma seção ou um material pelo nome
    /// (o catálogo, por exemplo); sem eles, ou quando devolvem nulo, valem as propriedades das tabelas.
    /// </summary>
    public static ModelCsvImport Read(string csv, Func<string, Section?>? sections = null, Func<string, Material?>? materials = null)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var errors = new List<LoadTableError>();
        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new Dictionary<string, int>();
        for (var i = 0; i < lines.Length; i++)
            if (Titles.FirstOrDefault(t => lines[i].TrimStart('﻿').StartsWith(t, StringComparison.Ordinal)) is { } title)
                blocks[title] = i;
        foreach (var t in new[] { Nodes, Members })
            if (!blocks.ContainsKey(t))
                errors.Add(new(1, $"Falta a tabela \"{t}\"."));
        if (errors.Count > 0)
            return new(null, errors);

        // Linhas de dados de uma tabela: do cabeçalho até o próximo título.
        IEnumerable<(int Line, List<string> Cells)> Rows(string title)
        {
            if (!blocks.TryGetValue(title, out var start))
                yield break;
            var header = true;
            for (var i = start + 1; i < lines.Length && !Titles.Any(t => lines[i].StartsWith(t, StringComparison.Ordinal)); i++)
            {
                if (lines[i].Trim().Length == 0 || lines[i].TrimStart().StartsWith('#'))
                    continue;
                if (header)
                {
                    header = false;
                    continue;
                }

                yield return (i + 1, LoadTableCsv.Split(lines[i], ';'));
            }
        }

        static string Cell(List<string> c, int i) => i < c.Count ? c[i].Trim() : "";
        static double Num(List<string> c, int i, string column) => Cell(c, i).Length == 0 ? 0 : LoadTableCsv.ParseNumber(Cell(c, i), column, ';');
        static int Int(List<string> c, int i, string column) => LoadTableCsv.ParseInt(Cell(c, i), column);

        void Each(string title, Action<List<string>> read)
        {
            foreach (var (line, cells) in Rows(title))
            {
                try
                {
                    read(cells);
                }
                catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
                {
                    errors.Add(new(line, e.Message));
                }
            }
        }

        var mats = new Dictionary<string, Material>(StringComparer.Ordinal);
        Each(Materials, c =>
        {
            var name = Cell(c, 0);
            mats[name] = materials?.Invoke(name) ?? new Material(name, Num(c, 1, "e"), Num(c, 3, "peso"), Num(c, 2, "g"), Num(c, 4, "dilatacao"),
                Num(c, 5, "densidade"));
        });
        var secs = new Dictionary<string, Section>(StringComparer.Ordinal);
        Each(Sections, c =>
        {
            var name = Cell(c, 0);
            secs[name] = sections?.Invoke(name) ?? new Section(name, Num(c, 1, "area"), Num(c, 2, "iy"), Num(c, 3, "iz"), Num(c, 4, "j"),
                Num(c, 5, "ay"), Num(c, 6, "az"));
        });

        var model = new StructuralModel();
        Each(Nodes, c => model.AddNode(Int(c, 0, "no"), Num(c, 1, "x"), Num(c, 2, "y"), Num(c, 3, "z")));
        Node NodeOf(int id) => model.FindNode(id) ?? throw new FormatException($"O nó {id} não existe na tabela de nós.");
        Each(Members, c =>
        {
            var section = Cell(c, 3);
            var material = Cell(c, 4);
            var s = secs.GetValueOrDefault(section) ?? sections?.Invoke(section) ?? throw new FormatException($"A seção \"{section}\" não está na tabela de seções.");
            var m = mats.GetValueOrDefault(material) ?? materials?.Invoke(material) ?? throw new FormatException($"O material \"{material}\" não está na tabela de materiais.");
            var behavior = LoadTableCsv.Normalize(Cell(c, 5)) switch
            {
                "" or "portico" => MemberBehavior.Frame,
                "trelica" => MemberBehavior.Truss,
                _ => throw new FormatException($"Tipo de barra \"{Cell(c, 5)}\" desconhecido (use portico ou trelica)."),
            };
            model.AddMember(new Member(Int(c, 0, "barra"), NodeOf(Int(c, 1, "no_inicial")), NodeOf(Int(c, 2, "no_final")), s, m, behavior)
            {
                RollAngle = Num(c, 6, "rotacao"),
                AxialLimit = LoadTableCsv.Normalize(Cell(c, 7)) switch
                {
                    "" => AxialLimit.None,
                    "tracao" => AxialLimit.TensionOnly,
                    "compressao" => AxialLimit.CompressionOnly,
                    _ => throw new FormatException($"Limite \"{Cell(c, 7)}\" desconhecido (use tracao, compressao ou deixe vazio)."),
                },
                ConnectionAtStart = EndsOf(Cell(c, 8)),
                ConnectionAtEnd = EndsOf(Cell(c, 9)),
            });
        });
        Each(Supports, c =>
        {
            var fixes = Enumerable.Range(1, 6).Select(i => Cell(c, i) switch
            {
                "1" => true,
                "0" or "" => false,
                var x => throw new FormatException($"\"{x}\" não é 0 nem 1 na restrição do apoio."),
            }).ToArray();
            model.AddSupport(new Support(NodeOf(Int(c, 0, "no")), fixes, Enumerable.Range(7, 6).Select(i => Num(c, i, "mola")).ToArray()));
        });

        if (errors.Count == 0 && blocks.TryGetValue(Loads, out var loadsAt))
        {
            var next = Titles.Select(t => blocks.GetValueOrDefault(t, -1)).Where(i => i > loadsAt).DefaultIfEmpty(lines.Length).Min();
            // A tabela de cargas fica entre linhas em branco do resto, com os números de linha do arquivo inteiro.
            var table = string.Join('\n', lines.Select((l, i) => i > loadsAt && i < next ? l : ""));
            errors.AddRange(LoadTableCsv.Import(model, table).Errors);
        }

        return errors.Count == 0 ? new(model, errors) : new(null, errors);
    }
}
