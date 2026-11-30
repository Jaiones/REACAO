# ADR 0004 — Modelo único 3D e elemento de barra completo

- **Situação:** aceita (decisão do João em 30/11/2026); código aguarda revisão no pull request
- **Data:** 30/11/2026
- **Substitui em parte:** ADR 0003 (o elemento plano de 3 graus de liberdade e o modelo plano separado deixam de existir)

## Decisão

### Um modelo só

- O modelo é sempre espacial: 6 graus de liberdade por nó (Ux, Uy, Uz, Rx, Ry, Rz), Z vertical.
- Pórtico plano e treliça plana são o caso particular `ModelSpace.PlaneXZ`: nós em Y = 0 e Uy, Rx e Rz impedidos em todos os nós. O solver é o mesmo.
- No modelo plano bastam A e Iy na seção (`Section.Plane`). Carga, nó, giro de seção ou trecho rígido fora do plano são erro de modelo.
- O solver plano da v0.1 e os tipos planos foram removidos. Os testes planos foram reescritos sobre o modelo único.

### Elemento de barra

| Recurso | Como foi feito | Fonte |
| --- | --- | --- |
| Rigidez 12×12 e eixos locais | x de I para J; y = Z global × x; z = x × y; barra vertical usa y = Y global; giro de seção em torno de x | Logan, 4ª ed., seção 5.5, eqs. 5.5.3 a 5.5.16 |
| Treliça espacial | Barra com flexão liberada nas duas pontas e sem torção | Logan, seção 3.7 |
| Deformação por cortante (Timoshenko) | Áreas de cisalhamento Asy e Asz na seção; φ = 12EI/(G·As·L²) na rigidez. As = 0 despreza (Euler-Bernoulli) | Logan, seção 4.1, eq. 4.1.15o; Martha, seção 3.1 e eq. 4.15 |
| Engastamento perfeito | Um método só para qualquer carga: barra solta numa ponta, deslocamentos pelo Princípio das Forças Virtuais (axial, cortante, torção, flexão), integração de Gauss exata por trecho | Martha, cap. 4 (PFV e seção 4.4.4) |
| Cargas na barra | Uniforme, trapezoidal ou triangular em trecho parcial, concentrada, momento concentrado, momento distribuído; locais, globais ou projetadas | Martha, Figura 4.45 (valores de conferência) |
| Liberações | Por extremidade e por grau de liberdade local: normal, dois cortantes, torção, dois fletores | Martha, cap. 7; Logan, seção 4.6 |
| Ligações semirrígidas | Rigidez finita no mesmo campo da liberação (mola de comprimento nulo entre barra e nó, eliminada por condensação) | Pfeil, seção 1.9.3 (conceito); condensação estática |
| Trechos rígidos | Offsets nas duas pontas, em eixos globais; u_extremidade = u_nó + θ_nó × offset | Cinemática de corpo rígido |
| Base elástica (Winkler) | Rigidezes Kx, Ky e Kz por barra, constantes ou com variação linear (solo com rigidez crescente com a profundidade). Superelemento: 32 trechos com matriz consistente (Hermite), nós internos condensados; a reação da base entra nos esforços internos e na conferência de equilíbrio | Modelo de Winkler (Hetényi); matriz consistente (Cook). Validação: AFNOR SSLL15 e SSLL16 |
| Empenamento impedido | Constante Cw na seção e, por barra, pontas com empenamento impedido. A rigidez GJ/L é dividida por 1 − tanh(a)/a, com a = λL/2 (duas pontas) ou λL (uma), λ = √(GJ/ECw) | Solução da equação de Vlasov para torque constante (Timoshenko e Gere, *Theory of Elastic Stability*) |

### Apoios e ações

| Recurso | Como foi feito | Fonte |
| --- | --- | --- |
| Apoio inclinado | Eixos próprios do apoio (matriz 3×3); os graus de liberdade do nó são girados antes da solução | Logan, seções 3.9 e 5.3 |
| Recalque | Deslocamento imposto por caso de carga nos graus fixos: K_ll·u_l = F_l − K_lr·u_r | Martha, seção 2.5 e cap. 6 |
| Temperatura e falta de ajuste | Variação uniforme e gradiente por barra (coeficiente α no material) e variação de comprimento imposta, tratadas como deformação inicial no engastamento perfeito | Martha, seção 4.3.1.2 |
| Rotação de nó sem rigidez | Autovalores do bloco de rotações do nó; direção nula é travada, mesmo inclinada | Propriedade de matriz positiva semidefinida |

## Por quê

- **Modelo único.** Um só caminho de cálculo para manter e validar. A interface e o arquivo `.reacao` passam a ter um formato só.
- **Engastamento perfeito pelo PFV.** Fórmulas de tabela valem para Euler-Bernoulli e para poucos casos de carga. Com cortante, trecho parcial e momento na barra, uma tabela vira dezenas de casos. O método geral cobre todos e reproduz a tabela do Martha nos testes.
- **Ligação semirrígida e liberação no mesmo campo.** Rótula é o limite de rigidez zero e ligação rígida é o limite infinito. A NBR 8800 classifica ligações por rigidez; o campo já fica pronto para a v0.8.
- **G explícito.** Presumir ν = 0,3 erraria em concreto e madeira sem aviso.
- **Empenamento por barra, sem 7º grau de liberdade.** A transmissão de empenamento num nó depende do detalhe da ligação e não tem regra geral; exige decisão de projeto por barra. O fator usado é exato para torque constante na barra.

## Validação externa

Além dos exemplos de livro, o solver reproduz 15 dos 16 casos da série SSLL da AFNOR (os mesmos usados no manual de verificação do Robot), o galpão de duas águas do manual de validação do Code_Aster em quatro carregamentos, onze exemplos de verificação do SAP2000, as fórmulas de Kleinlogel para pórticos (com e sem ligações flexíveis), estacas pelo modelo de Winkler (Hetényi e Reese–Matlock), 3 problemas de Castillo (2017) conferidos no Ftool e 5 exemplos do Hibbeler. Ver `docs/benchmarks.md`.

## Limites conhecidos

- **Base elástica:** é linear e age nos dois sentidos; não desliga à tração (levantamento da viga). A reação da base nos diagramas é linear entre 33 pontos da barra.
- **Barras curvas:** não existem. Arcos entram como poligonal (erro abaixo de 0,05% com barras de 1°). A seção variável entrou depois (ADR 0005).

- **Empenamento:** não há bimomento nem tensão de empenamento nos resultados. Com torque distribuído na barra, o fator é aproximado. O 7º grau de liberdade fica para a v0.4 (aço), junto com a verificação da NBR 8800.
- **Trechos rígidos:** o peso próprio e as cargas da barra atuam só no trecho deformável.
- **Diagramas:** seções igualmente espaçadas; os pontos de máximo ainda não são procurados.
- **Montagem densa** (Cholesky). Com 6 graus de liberdade por nó, o solver esparso é o próximo item do roteiro.
- **Conferência de equilíbrio:** a tolerância usa a soma dos módulos das cargas e reações, não a resultante. Em casos só de recalque ou de temperatura as reações se equilibram entre si, a resultante é nula e a escala antiga acusava erro onde não havia (achado ao rodar o Exemplo 1-005 do SAP2000).
- **Contraste extremo de rigidez:** simular barra incompressível com área exagerada (EA cerca de 10⁹ vezes EI/L²) fez a conferência de equilíbrio acusar perda de precisão no caso SSLL04. Com área mil vezes a real o resultado fecha com 5 algarismos. Fica como alerta de uso e como motivo para ter, no futuro, uma opção de barra axialmente rígida por restrição, em vez de rigidez alta.
- **Fontes fora do acervo:** a fórmula de empenamento e a cinemática dos trechos rígidos não vêm de livro consultado no acervo do projeto. Estão deduzidas no código e conferidas por limites e por solução fechada nos testes. Falta citar página quando o livro entrar no acervo.
