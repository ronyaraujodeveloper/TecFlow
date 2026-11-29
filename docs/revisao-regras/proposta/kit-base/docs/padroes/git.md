# Fluxo Git (base universal)

> Pensado para quem trabalha sozinho: sem pull request obrigatório. A revisão acontece antes do merge local com `/revisar-pr`, e o CI roda em todo push. Se o projeto ganhar mais pessoas, ative PR e proteção da `main` (§5).

## 1. Branches

- DEVE: `main` sempre implantável (é o que está, ou vai estar, na produção).
- DEVE: uma branch por tarefa, criada a partir da `main` atualizada, no formato `tipo/descricao-curta` (ex.: `feat/checkout-pix`, `fix/seguranca-a-usuarios-anonimos`). Os tipos são os mesmos dos commits.
- RECOMENDADO: branch de vida curta (até ~3 dias). Mudança pequena e segura (documentação, ajuste de texto) pode ir direto na `main`.
- Quando o projeto tem homologação: branch permanente `homologacao`, que **recebe merges das tarefas** e dispara a publicação da homologação. Ela nunca vai para a `main` inteira (pode conter tarefas recusadas); o que vai é cada tarefa aprovada. É a única branch em que `reset` + `push --force-with-lease` é permitido, para realinhá-la com a `main`. Não há branch de desenvolvimento: o desenvolvimento é a máquina local.

```
main ────────────────●──────► produção + tag
  \                 / merge da tarefa aprovada
   feat/xyz ───────┤
                    \ merge
homologacao ─────────●──────► publicação automática da homologação
```

## 2. Commits

- DEVE: Conventional Commits: `tipo(escopo): descrição no imperativo, em português`. Tipos: `feat`, `fix`, `docs`, `refactor`, `test`, `perf`, `build`, `ci`, `chore`, `style`. Quebra de compatibilidade: `!` depois do tipo e rodapé `BREAKING CHANGE:`.
- DEVE: um commit = uma mudança coerente que compila.
- DEVE: informar no corpo do commit o que um revisor precisaria saber: `[AllowAnonymous]` novo e o motivo, migration destrutiva, configuração nova.
- NÃO DEVE: commitar segredo, `.env`, backup, saída de teste ou arquivo temporário. Verificar: gitleaks no CI (e, opcionalmente, em pre-commit); `.gitignore`.

## 3. Antes de levar para a `main`

1. Rodar `/revisar-pr` (revisão do diff da branch contra a Definição de Pronto, segurança e padrões).
2. Conferir a Definição de Pronto (`definicao-de-pronto.md`).
3. Se o projeto tem homologação: a tarefa foi entregue na `homologacao` (`git merge --no-ff <branch>` + push) e validada lá.
4. Merge local: `git switch main`, `git pull`, `git merge --no-ff <branch>` e `git push`. Com homologação, não use `--squash`: a `main` precisa receber **os mesmos commits** que foram homologados (e assim dá para conferir com `git merge-base --is-ancestor`).
5. Conferir se o CI da `main` ficou verde. Se ficou vermelho, corrigir antes de qualquer outra tarefa.
6. Apagar a branch.

Migrations: depois que uma migration chegou na `homologacao`, ela não é mais editada (o banco da homologação já a aplicou). Para corrigir, cria-se uma migration nova.

## 4. Versão e changelog

- DEVE: tag `vAAAA.MM.DD[-n]` no commit que foi para produção. Motivo: saber exatamente o que está rodando e para onde voltar.
- O changelog é o `git log` entre tags. NÃO DEVE: manter lista manual de arquivos alterados.

## 5. Quando houver mais de uma pessoa

Ative: PR obrigatório, template de PR com o checklist da Definição de Pronto, proteção da `main` exigindo o status `ci` verde, bloqueio de force push.
