namespace Reacao.Interop.Revit;

/// <summary>
/// Medidas da ligação do pacote nos parâmetros da ligação padrão do Revit. Os nomes saíram dos tipos do Revit 2026 e foram
/// conferidos nele em 26/12/2026: o Revit guarda os números inteiros como int, as medidas em mm como double e os nomes como texto.
/// </summary>
public static class RevitConnectionSizes
{
    /// <summary>Parâmetros na ordem de gravar; vazio quando o tipo ou o pacote não tem as medidas, e a ligação fica com as do Revit.</summary>
    public static IReadOnlyList<(string Name, object Value)> Of(RevitConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var list = new List<(string, object)>();
        bool Has(params string[] keys) => keys.All(c.Values.ContainsKey);
        void Set(string name, double millimeters) => list.Add((name, Math.Round(millimeters, 3)));
        void Size(string name, string key) => Set(name, c.Values[key] * 1000);
        void Count(string name, double value) => list.Add((name, (int)Math.Round(value)));
        void Text(string name, string value) => list.Add((name, value));
        // Os três textos andam juntos. Só o A325 tem os diâmetros métricos no catálogo; o A307 começa em 12,7 mm.
        void Bolts(string prefix)
        {
            if (c.Texts.GetValueOrDefault("bolt.grade")?.Contains("A325", StringComparison.Ordinal) != true)
                return;
            Text($"{prefix}BoltsStandard", "ASTM A325M");
            Text($"{prefix}BoltsMaterial", "10.9");
            Text($"{prefix}BoltsSet", "Mu2S");
        }

        void Vertical()
        {
            Count("NumBolts", c.Values["bolt.rows"]);
            // Sem isto o passo gravado não vale: o Revit reparte as linhas pela altura da terça.
            Count("VertLayout", 1);
            if (c.Values["bolt.rows"] > 1)
                Size("VertIntermDist", "bolt.pitch");
            // Da mesa à primeira linha.
            if (Has("plate.height"))
                Set("VertStartDistGr1", 1000 * (c.Values["plate.height"] - c.Values["bolt.end"] - (c.Values["bolt.rows"] - 1) * c.Values["bolt.pitch"]));
        }

        void Welds(params string[] names)
        {
            foreach (var name in names.Where(_ => Has("weld.leg")))
                Size(name, "weld.leg");
        }

        switch (c.Type)
        {
            case "Base plate" when Has("plate.thickness", "plate.width", "plate.height", "anchor.diameter", "anchor.pitch", "anchor.columns", "anchor.gauge") && !Has("anchor.embedment"):
                // Medidas totais da placa, e não folgas a partir do perfil.
                Count("BaseLayout", 1);
                Size("BaseThickness", "plate.thickness");
                Size("BaseLength", "plate.height");
                Size("BaseWidth", "plate.width");
                Count("RowNumber", 2);
                Size("RowInterDist", "anchor.pitch");
                Count("ColumnNumber", c.Values["anchor.columns"]);
                Size("ColumnInterDist", "anchor.gauge");
                if (Math.Abs(c.Values["anchor.diameter"] - 0.019) < 0.0002)
                {
                    // O Ø19 (3/4") só existe nesta família do catálogo do Revit, e só na classe 10.9.
                    Text("AnchorType", "US Hooked Anchors");
                    Text("AnchorGrade", "10.9");
                    Text("AnchorAssembly", "MuS");
                    Set("AnchorDiameter", 19.05);
                    Set("AnchorLength", 457.2);
                }
                else
                {
                    Size("AnchorDiameter", "anchor.diameter");
                }

                Welds("WeldWebValue", "WeldFlangeTopValue", "WeldFlangeBottomValue");
                break;

            case "Single side end plate" when Has("plate.thickness", "plate.height", "plate.above", "bolt.diameter", "bolt.gauge", "bolt.edge", "bolt.end") && Rows(c) is { } rows:
                Bolts("");
                Size("PlateThickness", "plate.thickness");
                Size("BoltsDiameter", "bolt.diameter");
                Size("LayoutDist", "plate.above");
                // Com 1, o Revit fica com o gabarito do perfil e recusa a distância.
                Count("BoltsOnGaugeLines", 0);
                Size("CenterDistance", "bolt.gauge");
                Size("EdgeDist1", "bolt.edge");
                Size("EdgeDist2", "bolt.edge");
                Size("EdgeDistance", "bolt.end");
                for (var i = 0; i < 3; i++)
                {
                    Count($"NoBoltsGr{i + 1}", i < rows.Count ? rows[i].Count : 0);
                    if (i < rows.Count && rows[i].Count > 1)
                        Set($"SpacingGr{i + 1}", (rows[i][0] - rows[i][1]) * 1000);
                }

                if (rows.Count > 1)
                    Set("Dist2FirstGr", (rows[0][^1] - rows[1][0]) * 1000);
                if (rows.Count > 2)
                    Set("Dist2SecGr", (rows[1][^1] - rows[2][0]) * 1000);
                Set("EndDistance", (c.Values["plate.height"] - c.Values["bolt.end"] - (rows[0][0] - rows[^1][^1])) * 1000);
                Welds("Sec1Web", "Sec1FlTop", "Sec1FlBottom");
                break;

            case "Gusset plate at one diagonal" when Has("plate.thickness", "bolt.diameter", "bolt.rows", "bolt.columns", "bolt.gauge", "bolt.end"):
                Bolts("GD");
                Size("PlateThickness", "plate.thickness");
                Size("GDDiameter", "bolt.diameter");
                Count("GDNoLines", c.Values["bolt.columns"]);
                if (c.Values["bolt.columns"] > 1)
                    Size("IntermedDistLines", "bolt.gauge");
                Count("GDNoColumns", c.Values["bolt.rows"]);
                if (c.Values["bolt.rows"] > 1)
                    Size("IntermedDistCols", "bolt.pitch");
                Size("DistBoltDiag", "bolt.end");
                Size("DistBoltGusset", "bolt.end");
                if (Has("plate.side", "plate.gap"))
                {
                    // 3 = lados paralelos à diagonal. As projeções trocam de sinal conforme o lado da montagem: quem grava confere a chapa que saiu.
                    Count("Chamfer", 3);
                    Size("Projection1", "plate.side");
                    Size("Projection2", "plate.side");
                    Set("Projection4", 0);
                    Size("DistBtwBeams", "plate.gap");
                }

                Welds("BeamGussetWeldTh");
                break;

            case "Single purlin plate" when Has("plate.thickness", "plate.width", "bolt.diameter", "bolt.rows", "bolt.pitch", "bolt.end"):
                Size("CleatThick", "plate.thickness");
                Count("CreateRib", 0);
                Size("BoltDiameter1", "bolt.diameter");
                // Uma coluna no meio da chapa, que anda com ela: o parafuso fica onde o cálculo o pôs na terça, e a borda sai maior.
                Count("HorizLayout", 1);
                Set("HorizontalDistance", 0);
                Set("EdgeDist", c.Values["plate.width"] * 500);
                Size("EdgeDist2", "bolt.end");
                if (Along(c) is { Count: > 0 } at)
                    Set("CleatOffsetHor", -1000 * at[0]);
                Vertical();
                Welds("WeldSize1");
                break;

            case "Moment connection":
                // Viga soldada direto na mesa: sem as chapas de espera, que o tipo do Revit põe com a solda de penetração, e com o menor recorte que ele aceita.
                Count("TopBackingBar", 0);
                Count("BottomBackingBar", 0);
                Set("TopRadius", 1);
                Set("BottomRadius", 1);
                break;

            case "Lap purlin plate" when Has("plate.thickness", "bolt.diameter", "bolt.rows", "bolt.pitch", "bolt.edge", "bolt.end") && Along(c) is { Count: > 0 } along:
                Size("CleatThick", "plate.thickness");
                Count("CreateRib", 0);
                Size("BoltDiameter1", "bolt.diameter");
                Count("noBolts", 2);
                Set("HorizontalDistance", 2000 * along[0]);
                Size("HorizEdgeDistance", "bolt.edge");
                Size("EdgeDist", "bolt.end");
                Size("VertEdgeDist", "bolt.end");
                Vertical();
                if (along.Count > 1)
                {
                    Set("DistanceGroup1", 1000 * along[^1]);
                    Set("DistanceGroup2", 1000 * along[^1]);
                }

                Welds("WeldSize1");
                break;
        }

        return list;
    }

    /// <summary>Nome curto da ligação nas listas de chapas e parafusos do Revit.</summary>
    public static string NameOf(string type) => type switch
    {
        "Base plate" => "Base",
        "Single side end plate" => "Chapa de topo",
        "Gusset plate at one diagonal" => "Cartela",
        "Single purlin plate" => "Terça",
        "Lap purlin plate" => "Emenda de terça",
        _ => type,
    };

    /// <summary>Nome dos parafusos na lista do Revit, com o aço do cálculo: o catálogo dele não tem todos, e a norma que ele mostra pode ser outra.</summary>
    public static string BoltName(RevitConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return c.Texts.TryGetValue("bolt.grade", out var grade) ? $"{NameOf(c.Type)}, {grade}" : NameOf(c.Type);
    }

    /// <summary>O que o Revit não mostra igual ao cálculo mesmo com as medidas gravadas; nulo quando nada.</summary>
    public static string? Difference(RevitConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var list = new List<string>();
        if (c.Texts.TryGetValue("anchor.grade", out var anchor))
            list.Add($"o chumbador de {anchor} aparece com a classe do catálogo do Revit (10.9)");
        if (c.Type == "Single purlin plate" && Along(c) is { Count: > 0 } along && along[0] > 0.001)
            list.Add($"a chapa sai {along[0] * 1000:0} mm para o lado da terça, porque o Revit põe os parafusos no meio dela");
        if (c.Type == "Moment connection")
            list.Add($"a solda da viga no pilar não aparece{(c.Values.TryGetValue("weld.leg", out var leg) ? $" (filete de {leg * 1000:0} mm)" : "")}: anote na folha");
        if (c.Texts.TryGetValue("bolt.grade", out var bolt) && !bolt.Contains("A325", StringComparison.Ordinal))
            list.Add($"o parafuso {bolt} aparece com a classe do catálogo do Revit (10.9)");
        return list.Count == 0 ? null : $"{c.Type}: {string.Join("; ", list)}. Valem os do memorial.";
    }

    /// <summary>Alturas das linhas de parafusos, de cima para baixo, em até três grupos: a de cima, as do meio com passo igual e a de baixo.</summary>
    private static List<List<double>>? Rows(RevitConnection c)
    {
        var z = Groups(c, "z").OrderDescending().ToList();
        if (z.Count <= 3)
            return z.Count == 0 ? null : z.Select(v => new List<double> { v }).ToList();
        var middle = z[1..^1];
        return middle.Zip(middle.Skip(1), (a, b) => a - b).All(s => Math.Abs(s - (middle[0] - middle[1])) < 1e-4) ? [[z[0]], middle, [z[^1]]] : null;
    }

    /// <summary>Distâncias dos grupos de parafusos ao apoio ao longo das terças, sem repetir.</summary>
    private static List<double> Along(RevitConnection c) => Groups(c, "x").Select(x => Math.Round(Math.Abs(x), 4)).Distinct().Order().ToList();

    private static IEnumerable<double> Groups(RevitConnection c, string axis)
    {
        for (var i = 1; c.Values.TryGetValue($"bolt.{i}.{axis}", out var v); i++)
            yield return v;
    }
}
