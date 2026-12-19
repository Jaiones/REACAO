using System.Globalization;
using System.Text;
using Reacao.Benchmarks;
using Reacao.OpenSees;

// Validação pública (roteiro 10.3): roda cada caso no Reação e, se o OpenSeesPy estiver instalado, no OpenSees, e
// escreve a tabela "referência × motor × diferença". Uso: dotnet run --project tests/Reacao.Benchmarks -- [saida.md]
// [--sem-opensees]. Sai com código 1 se alguma grandeza do Reação ficar fora da tolerância.
var output = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
OpenSeesInstallation? opensees = null;
string openseesNote;
if (args.Contains("--sem-opensees"))
{
    openseesNote = "não rodado (--sem-opensees)";
}
else
{
    var located = await OpenSeesLocator.LocateAsync();
    opensees = located.IsUsable ? located.Installation : null;
    openseesNote = opensees is null ? "não instalado nesta máquina: coluna pulada" : opensees.Engine.ToString();
}

var c = CultureInfo.InvariantCulture;
var md = new StringBuilder();
md.AppendLine("# Validação pública do Reação").AppendLine();
md.AppendLine("Gerado por `dotnet run --project tests/Reacao.Benchmarks`. Cada caso compara o valor publicado na fonte com o de cada motor;");
md.AppendLine("a diferença é relativa ao valor de referência e a tolerância é a do arredondamento publicado. Só os números e a citação vêm da fonte.").AppendLine();
md.AppendLine($"- Reação: {EngineInfo.Reacao}");
md.AppendLine($"- OpenSees: {openseesNote}");
md.AppendLine($"- Data: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC").AppendLine();

var failures = 0;
foreach (var bench in Cases.All)
{
    md.AppendLine($"## {bench.Id}: {bench.Description}").AppendLine();
    md.AppendLine($"Fonte: {bench.Source}.").AppendLine();
    md.AppendLine("| Grandeza | Motor | Referência | Obtido | Diferença | Situação |");
    md.AppendLine("| --- | --- | ---: | ---: | ---: | --- |");

    var (model, analyses) = bench.Build();
    var engines = new List<(string Name, EngineResults Results)> { ("Reação", ReacaoEngine.Run(model, analyses)) };
    if (opensees is not null)
    {
        var (m2, a2) = bench.Build(); // modelo novo: o exportador não compartilha estado com a outra rodada
        engines.Add(("OpenSees", (await OpenSeesBridge.RunAsync(m2, a2, opensees)).Results));
    }

    foreach (var check in bench.Checks)
    {
        foreach (var (name, results) in engines)
        {
            double? value;
            try
            {
                value = check.Read(results);
            }
            catch (Exception e) when (e is KeyNotFoundException or ArgumentOutOfRangeException or IndexOutOfRangeException)
            {
                value = null; // o motor não concluiu a análise: os diagnósticos vão abaixo da tabela
            }

            var diff = value is { } v ? (v - check.Reference) / Math.Abs(check.Reference) : double.NaN;
            if (Math.Abs(diff) < 5e-7)
                diff = 0; // sem "-0%" na tabela
            var ok = Math.Abs(diff) <= check.Tolerance;
            if (!ok && name == "Reação")
                failures++;
            md.AppendLine(c, $"| {check.Quantity} | {name} | {check.Reference:G6} | {(value is null ? "—" : value.Value.ToString("G6", c))} | " +
                $"{(value is null ? "—" : (diff * 100).ToString("0.####", c) + "%")} | {(value is null ? "sem resultado" : ok ? "dentro" : "fora")} (tol. {check.Tolerance * 100:0.####}%) |");
        }
    }

    foreach (var (name, results) in engines.Where(e => e.Results.IsEmpty))
        md.AppendLine().AppendLine($"{name}: " + string.Join(" | ", results.Diagnostics.Select(d => d.Message)));
    md.AppendLine();
}

md.AppendLine(failures == 0 ? "Todas as grandezas do Reação ficaram dentro da tolerância." : $"{failures} grandeza(s) do Reação fora da tolerância.");
var text = md.ToString();
if (output is null)
    Console.Write(text);
else
{
    File.WriteAllText(output, text);
    Console.WriteLine($"Tabela em {Path.GetFullPath(output)}. Fora da tolerância (Reação): {failures}.");
}

return failures == 0 ? 0 : 1;
