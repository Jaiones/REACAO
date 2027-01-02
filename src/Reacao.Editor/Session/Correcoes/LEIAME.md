# Correções contra a segurança, uma por arquivo

Corrigiu uma conta que deixava passar peça que não passa? Crie aqui `Correcao<PR>.cs` (com uma letra no fim se o PR tem mais de uma: `Correcao1810a.cs`, `Correcao1810b.cs`). Só isso: não há número, lista nem constante para acertar, e dois PRs não entram em conflito.

```csharp
using Reacao.Core.Model;

namespace Reacao.Editor.Session;

public static partial class SafetyFixes
{
    // PR, formato do arquivo no dia, o que a correção toca no modelo e o que refazer (minúscula, sem ponto no fim).
    private static Fix Correcao1810 => new(1810, 68, Steel, "barras de aço do galpão gerado: gere de novo (…)");
}
```

- A propriedade tem o nome do arquivo. É propriedade (`=>`), não campo.
- As funções que escolhem as peças (`Steel`, `Concrete`, `Wind`, `Footings`…) estão em `SafetyFixes.cs`; a que só esta correção usa fica neste arquivo.
- O texto é o que aparece ao abrir o projeto. Não repita no CHANGELOG.
- Não renomeie nem apague um arquivo que já está no main: os projetos gravam o nome dele.

O porquê está na ADR 0291.
