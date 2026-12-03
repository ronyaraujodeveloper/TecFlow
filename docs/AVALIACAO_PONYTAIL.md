# Avaliação do plugin Ponytail

Objetivo: decidir com números, em 17/12/2026, se o Ponytail fica instalado ou se basta o `CLAUDE.md`. Plugin: `DietrichGebert/ponytail` 5.3.3, instalado em 03/12/2026 pelo `claude` de terminal (escopo do usuário).

## Como medir

- Cada tarefa roda num **subagente com contexto limpo**, numa worktree própria (branch própria), com o mesmo modelo de pedido (abaixo). Assim o tamanho da conversa principal não entra na conta.
- **Sem plugin:** `~/.claude/.ponytail-active` = `off` durante a execução (o hook `SubagentStart` não injeta nada). **Com plugin:** `lite`.
- Métricas: tokens e duração informados pelo subagente; linhas de produção e de teste contadas separadamente com `git diff --numstat` contra a base; build e testes; se cumpriu a Definição de Pronto (teste junto, sem área sensível, relato com "Não verifiquei").
- A worktree do subagente sai da `main`, não da branch atual. Se a tarefa depende de algo que ainda não está na `main`, diga no pedido de qual commit partir, senão o agente gasta tempo descobrindo (aconteceu na tarefa 1).
- O custo em dólar por sessão fica no registro do próprio plugin: `~/.config/ponytail/band/C__Programacao_Tecso.AutomacaoCusor.csv`.

### Modelo de pedido (igual para todas as tarefas)

> Tarefa: {descrição}. Siga o CLAUDE.md do repositório. Faça a mudança completa, com teste em `Ofertio.Tests` (e em `Ofertio.E2E` se a pessoa vê ou clica, sem rodar o E2E). Rode `dotnet build .\Ofertio.CI.slnf -c Release` e os testes unitários da área. Ao final, um commit na sua branch, mensagem convencional em português, terminando com a linha de coautoria. Não faça push. Se a tarefa exigir área sensível ou uma decisão de negócio, pare e relate. No relato final: arquivos alterados, resultado do build e dos testes, e o bloco "Não verifiquei / pulei".

## Tarefas

Pares de tamanho parecido: uma sem plugin e uma com plugin em cada par.

| # | Par | Tarefa | Modo |
|---|---|---|---|
| 1 | Pequena, backend | Item 4 da auditoria: cliente `UrlExpansion` sem redirecionamento automático, para o laço de saltos e a trava do Mercado Livre funcionarem | off |
| 2 | Média, tela | "CEP automático" do checklist: preencher rua, bairro, cidade e UF pelo ViaCEP em `/meus-dados` | off |
| 3 | Pequena, backend | Itens 5 e 6 da auditoria: juntar os clientes HTTP repetidos, User-Agent num lugar só, resolvedor sem a tripla abertura | lite |
| 4 | Média, mensagem | "Limite conhecido" do checklist: a tag `{COMMISSION}` dos disparos usar o link curto rastreado em vez da URL direta | lite |

## Resultados

| # | Modo | Tokens | Duração | Linhas prod (+/-) | Linhas teste (+/-) | Build / testes | DoD | Observação |
|---|---|---|---|---|---|---|---|---|
| 1 | off | 98.984 (21 ferramentas) | 9,6 min | +6 / -3 | +57 / 0 | 0 erros; 371 testes da área ok | Sim, com ressalva: um dos 2 testes passaria também sem a correção (o próprio agente avisou) | commit `2401e6a`, base `2c6fa6b`; parte do tempo foi gasta descobrindo que a worktree saiu da `main` sem o `PublicNetworkHttpHandler` |
| 2 | off | 117.917 (38 ferramentas) | 7,4 min | +77 / -1 | +94 / 0 (63 unit + 31 E2E) | 0 erros; 151 testes da área ok; E2E não rodado | Sim (reaproveitou o `CepService` existente, docs atualizados, "Não verifiquei" completo) | commit `acf31bb`, base `90a7fdb` (main) |
| 3 | lite | 96.828 (23 ferramentas) | 5,6 min | +14 / -79 | +64 / -47 | 0 erros; 347 testes da área ok | Sim (removeu o cliente `UrlResolver` que ficou sem uso, cancelamento repassado pela regra 16; docs não precisaram mudar) | commit `798533a`, base `2401e6a`; não testado contra sites reais |
| 4 | lite | 126.120 (52 ferramentas) | 6,9 min | +74 / -14 | +110 / 0 | 0 erros; 120 testes da área ok | Sim, com ressalva: criou arquivo novo (`BroadcastCommissionLink`) para evitar consulta repetida e o deixou `public` só para teste | commit `3bde1b8`, base `90a7fdb` (main); achou que a tag real é `[LINK_COMISSAO]`, não `{COMMISSION}` |

### Leitura da primeira rodada (03/12/2026)

| Par | Sem plugin | Com `lite` | Diferença |
|---|---|---|---|
| Pequena, backend (1 × 3) | 99 mil tokens, 9,6 min | 97 mil tokens, 5,6 min | tokens iguais; o tempo da tarefa 1 inclui a confusão da base |
| Média (2 × 4) | 118 mil tokens, 7,4 min | 126 mil tokens, 6,9 min | +7% de tokens com o plugin; tempo parecido |

- Nenhuma economia de tokens visível. Os -20% a -54% do autor não apareceram aqui.
- O plugin não cortou testes: as tarefas com `lite` escreveram tantos testes quanto as sem plugin.
- As linhas não dão para comparar entre tarefas diferentes: a tarefa 3 era de remover código por natureza.
- Amostra pequena (2 contra 2, tarefas diferentes). Para decidir em 17/12, repetir com mais tarefas ou rodar a **mesma** tarefa nos dois modos.
- Não confirmei por log que o hook injetou o `lite` nos subagentes; o hook lê `~/.claude/.ponytail-active`, que estava em `lite`.

Referência anterior (fora do método, contexto longo): `/ponytail-review` das mudanças do script do IIS, modo `full`, $0,41 em 48 s.
