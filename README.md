# RimWorld Viewer Control

Cada espectador escolhe um colono de uma partida de RimWorld, acompanha esse colono por uma página no navegador e envia tarefas para ele. O jogo continua sendo a autoridade: o navegador só envia a intenção, e o mod confere as regras antes de executar.

Estado em 01/12/2026: protótipo funcional, para uso **somente no computador do jogador**. Leia [Limitações e problemas conhecidos](#limitações-e-problemas-conhecidos) antes de usar com outras pessoas.

## O que funciona

- **Câmera do colono:** imagem do jogo ao redor do colono escolhido, mesmo fora da tela do jogador.
- **Vários colonos ao mesmo tempo:** os colonos assistidos são desenhados em revezamento.
- **Painel do colono:** atividade, movimento, saúde, ferimentos, necessidades, armas, roupas e inventário.
- **Tarefas em três grupos:**

  | Aba | Conteúdo |
  | --- | --- |
  | Colono | Comer, dormir, recreação e repouso de paciente |
  | Trabalho | Produção de recursos: plantar, colher, cortar plantas, cozinhar, caçar, pescar, minerar, forjar, costurar, fabricar, arte, animais e pesquisa |
  | Colônia | Todos os outros trabalhos, como construir, demolir, transportar, limpar, incêndios, medicina e cuidados |

- **Ordens:** o clique numa tarefa manda o colono fazê-la, como o "Priorizar" do botão direito. A página mostra se o jogo aceitou ou o motivo da recusa.
- **Controle do jogador:** uma janela no jogo liga e desliga os comandos dos espectadores.

## Como funciona

```
RimWorld + mod PawnObserver
        │  arquivos na pasta de dados do RimWorld  (nos dois sentidos)
        ▼
Servidor local (ASP.NET Core, http://127.0.0.1:5058)
        │  HTTP
        ▼
Página no navegador (HTML, CSS e JavaScript sem dependências)
```

O mod e o servidor não se conectam pela rede: trocam arquivos. Assim a interface e o servidor podem mudar sem mexer na coleta de dados.

## Requisitos

- Windows
- RimWorld 1.6 (testado na 1.6.4871)
- [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0)

O mod não precisa do Harmony. O projeto compila contra as DLLs do jogo, por padrão em `C:\Program Files (x86)\Steam\steamapps\common\RimWorld`. Se o jogo estiver em outro lugar, passe `-p:RimWorldManaged="...\RimWorldWin64_Data\Managed"` na compilação.

## Download

Baixe na página de [Releases](https://github.com/Flokinho3/pawnobserver/releases). Cada pacote vem com o seu próprio arquivo `.sha256`.

| Pacote | Conteúdo | Como usar |
| --- | --- | --- |
| `PawnObserver-mod-<versão>.zip` | Mod do RimWorld | Extraia na pasta `Mods` do jogo e ative o PawnObserver |
| `PawnObserver-server-<versão>.zip` | Servidor e página | Instale o [.NET 8 ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/8.0), extraia e abra `Iniciar servidor.cmd` |

### Conferir o download

Rode na pasta do arquivo baixado e compare com o conteúdo do `.sha256` correspondente:

```powershell
Get-FileHash .\PawnObserver-mod-0.1.0.zip -Algorithm SHA256
```

```powershell
Get-FileHash .\PawnObserver-server-0.1.0.zip -Algorithm SHA256
```

Os 64 caracteres precisam ser iguais (maiúsculas ou minúsculas não importam). Se forem diferentes, não use o arquivo.

### Gerar os pacotes

Cria os dois `.zip` e os dois `.sha256` na pasta `dist/`:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 0.1.0
```

Cada nova geração pode produzir um hash diferente. Publique sempre o `.zip` junto com o `.sha256` criado na mesma execução.

## Instalação a partir do código

Os comandos abaixo partem da pasta do projeto, no PowerShell.

### 1. Compilar o mod

```powershell
dotnet build PawnObserver\Source -c Release
```

### 2. Instalar no jogo (com o RimWorld fechado)

```powershell
$destino = "C:\Program Files (x86)\Steam\steamapps\common\RimWorld\Mods\PawnObserver"
New-Item -ItemType Directory -Force "$destino\About", "$destino\Assemblies" | Out-Null
Copy-Item PawnObserver\About\About.xml "$destino\About\" -Force
Copy-Item PawnObserver\Assemblies\PawnObserver.dll "$destino\Assemblies\" -Force
```

Depois, ative **PawnObserver** na lista de mods do jogo. A cada nova compilação, copie a DLL outra vez com o jogo fechado.

### 3. Iniciar o servidor

```powershell
dotnet run --project Server
```

### 4. Acompanhar um colono

1. Salve a partida: as ordens dos espectadores alteram o jogo.
2. Carregue a partida.
3. Abra `http://127.0.0.1:5058` e escolha um colono.

A página precisa estar **visível**. Uma aba ou janela escondida para de pedir imagens, para não gastar desempenho do jogo. Para dois espectadores no mesmo computador, use duas janelas lado a lado.

### Janela do mod no jogo

| Botão | Efeito |
| --- | --- |
| Capturar momento | Grava os dados dos colonos em `pawnobserver_capture_<tick>.json` |
| Comandos: ligados / desligados | Permite ou recusa as ordens dos espectadores. Volta para **ligados** quando o jogo é reiniciado |

## Estrutura do projeto

| Caminho | Conteúdo |
| --- | --- |
| `PawnObserver/About/` | Metadados do mod |
| `PawnObserver/Source/` | Código C# do mod (.NET Framework 4.7.2) |
| `PawnObserver/Assemblies/` | DLL gerada pela compilação |
| `Server/` | Servidor local (.NET 8), descrito em [Server/README.md](Server/README.md) |
| `Web/` | Página do espectador |
| `scripts/` | Geração dos pacotes para download |
| `docs/DEPENDENCIAS_E_ARQUITETURA.md` | Proposta inicial de arquitetura, anterior à implementação |
| `About/`, `Source/` | Primeiro esqueleto do mod, sem projeto de compilação e não usado |

### Arquivos do mod

| Arquivo | Responsabilidade |
| --- | --- |
| `PawnObserverMod.cs` | Entrada do mod |
| `PawnObserverComponent.cs` | Define quando cada exportação, a câmera, as listas e as ordens rodam |
| `PawnSnapshot.cs` | Monta o JSON com os dados dos colonos |
| `PawnViewCamera.cs` | Segunda câmera que desenha ao redor dos colonos assistidos |
| `WorkTasks.cs` | Lista os trabalhos que cada colono pode fazer agora e classifica por grupo |
| `PersonalTasks.cs` | Comer, dormir e recreação |
| `ViewerOrders.cs` | Valida e executa as ordens |
| `PawnObserverCaptureWindow.cs` | Janela com os botões no jogo |

### Arquivos da página

| Arquivo | Responsabilidade |
| --- | --- |
| `index.html`, `styles.css` | Estrutura e aparência |
| `app.js` | Estado da colônia e painel de detalhes |
| `camera.js` | Botões dos colonos e imagem da câmera |
| `tasks.js` | Abas de tarefas e envio de ordens |

## Arquivos trocados entre o mod e o servidor

Todos ficam em `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios`.

| Arquivo | Quem grava | Quando | Conteúdo |
| --- | --- | --- | --- |
| `pawnobserver.json` | Mod | A cada 2 s, com o jogo sem pausa | Dados dos colonos |
| `pawnobserver_focus.txt` | Servidor | A cada pedido de um espectador | Ids dos colonos assistidos, um por linha |
| `pawnobserver_view_<id>.jpg` / `.json` | Mod | Várias vezes por segundo | Imagem do colono e tempos medidos |
| `pawnobserver_tasks_<id>.json` | Mod | A cada 6 s por colono assistido | Tarefas disponíveis |
| `pawnobserver_order_<ordem>.txt` | Servidor | A cada ordem | Id da ordem, do colono e chave da tarefa. O mod apaga ao ler |
| `pawnobserver_orderresult_<id>.json` | Mod | Após cada ordem | Aceita ou recusada, com mensagem |
| `pawnobserver_live.json` | Mod | A cada 1 s | Câmera do jogador e posições. Sem uso hoje |
| `pawnobserver_capture_<tick>.json` | Mod | Botão "Capturar momento" | Cópia dos dados naquele instante |

Os arquivos por colono e as capturas não são apagados automaticamente.

## Formato dos dados

### Estado da colônia (`/api/state`)

Entram apenas os colonos livres do mapa que o jogador está vendo.

```json
{
  "world": { "name": "Puna", "tick": 321600, "map": { "width": 250, "height": 250 } },
  "pawns": [
    {
      "id": "Human179",
      "name": "Pearson",
      "position": { "x": 116, "z": 149 },
      "health": {
        "alive": true, "downed": false, "pain": 0.0, "bleeding": 0.0,
        "capacities": { "consciousness": 1.0, "moving": 1.0, "manipulation": 0.94,
                        "sight": 1.0, "breathing": 1.0, "bloodPumping": 1.0 },
        "hediffs": [ { "def": "Gunshot", "part": "braço direito", "severity": 3.0 } ]
      },
      "needs": { "food": 0.93, "rest": 0.32, "mood": 0.33 },
      "activity": { "job": "FinishFrame", "target": { "def": "Frame_Wall", "cell": { "x": 80, "z": 169 } } },
      "movement": { "moving": true, "destination": { "x": 81, "z": 168 } },
      "equipment": [],
      "apparel": [ "Apparel_BasicShirt", "Apparel_Pants" ],
      "inventory": [ { "def": "MealSurvivalPack", "count": 1 } ],
      "carrying": null,
      "skills": { "Construction": 13, "Mining": 6 },
      "traits": [ "Beauty", "Greedy" ]
    }
  ]
}
```

- `equipment` são as armas equipadas; roupas ficam em `apparel`; `carrying` é o item nas mãos naquele momento.
- Necessidades e capacidades vão de 0 a 1.
- Campos sem valor vêm como `null`; listas vazias continuam listas.
- Coordenadas são células do mapa (`x`, `z`).
- Vários valores ainda são nomes internos do jogo (`def`).

### Tarefas (`/api/tasks?id=`)

```json
{
  "id": "Human179",
  "tick": 321600,
  "blocked": null,
  "current": "Jogando ferraduras.",
  "tasks": [
    { "key": "need|food", "category": "self", "work": "Alimentação", "priority": null,
      "passion": "None", "skill": null, "level": 0.47, "label": "Consumindo refeição simples", "distance": 8 },
    { "key": "GrowerSow|c|94,142", "category": "work", "work": "Agricultura", "priority": 3,
      "passion": "Major", "skill": 8, "level": null, "label": "Plantando", "distance": 1 }
  ],
  "incapable": [ "Arte" ],
  "switchedOff": [ "Medicina" ]
}
```

| Campo | Significado |
| --- | --- |
| `category` | `self` (Colono), `work` (Trabalho) ou `colony` (Colônia) |
| `key` | `<trabalho>\|t\|<id do objeto>`, `<trabalho>\|c\|<x>,<z>`, `need\|food`, `need\|rest` ou `joy\|<recreação>` |
| `blocked` | Motivo para não receber ordens: morto, fora do mapa, caído, em crise ou recrutado |
| `incapable` | Trabalhos que o colono não consegue fazer |
| `switchedOff` | Trabalhos com prioridade desligada no jogo |

Os textos (`label`, `work`, `current`) vêm no idioma do jogo.

### Regras das ordens

- O mod usa o mesmo filtro do menu "Priorizar": descarta o que o colono não pode fazer, o que está desligado, proibido, fora da área permitida ou inalcançável.
- Aparece **um alvo para cada tarefa do jogo** (por exemplo, um para plantar e outro para colher): o válido mais próximo.
- A ordem é conferida de novo quando chega. Ordens com mais de 10 segundos são descartadas.
- O servidor só aceita ordem para colono assistido, com intervalo mínimo de 1 segundo por colono.
- Cada ordem aceita gera um aviso no jogo e uma linha no `Player.log`.

## Desempenho

A câmera desenha em 800×450, com 18 células de altura, até 10 imagens por segundo por colono e no máximo 20 por segundo no total. As listas de tarefas são calculadas aos poucos, com meta de 1,5 ms por quadro; uma busca isolada pode passar disso.

Medições em um Ryzen 7 1700X com RX 580, em momentos diferentes da mesma partida, portanto **não comparáveis com precisão**:

| Situação | Velocidade | Ticks/s (alvo) | FPS |
| --- | --- | --- | --- |
| 1 colono, primeira versão da câmera | 3 | ~250 (360) | 26 |
| 1 colono, câmera otimizada | 3 | 342 (360) | 49 |
| 2 colonos com a primeira lista de tarefas | 1 | 58 (60) | 52 |
| 2 colonos com os três grupos de tarefas | 1 | 49,5 (60) | 27 |

A queda na última linha **ainda não tem causa confirmada**. A suspeita são as buscas de comida e recreação, refeitas a cada 6 segundos.

O RimWorld depende quase todo de um único núcleo do processador, por isso a placa de vídeo pode ficar ociosa.

## Limitações e problemas conhecidos

### Segurança

- **Não exponha o servidor à rede ou à internet.** Não há login, e ele escuta só em `127.0.0.1`.
- Pedidos que alteram algo (assistir um colono e enviar ordens) são recusados quando vêm de outros sites.
- Qualquer valor mostrado no painel de detalhes é tratado como texto (`esc()` em `app.js`). Mantenha essa regra em código novo.
- Qualquer página ou programa local que assista um colono pode comandá-lo. **Não há reserva** de um colono por espectador.

### Funcionamento

- Comer e dormir aparecem na lista, mas a ordem ainda não foi testada no jogo. Recreação e trabalhos foram testados.
- O quadrado de seleção e a linha de caminho do jogador aparecem na imagem do colono (mantidos de propósito).
- Efeitos que o jogo aplica só à câmera principal, como clima e ajuste de cor, podem sair diferentes na imagem do colono.
- Nada é desenhado enquanto o jogador está no mapa-múndi ou em outro mapa.
- Se a câmera encontrar um erro, ela se desliga até o jogo ser reiniciado. O motivo fica no `Player.log`.
- O estado da colônia (painel de detalhes) só se atualiza com o jogo sem pausa. Imagens, listas e ordens continuam durante a pausa.
- O nome mostrado é o curto do jogo (por exemplo, "Pearson" para Satsuki Pearson).
- A câmera usa campos internos do RimWorld; uma atualização do jogo pode quebrá-la.
- Compatibilidade com mods que alteram trabalhos ou recreação não foi verificada.

## Licença

[MIT](LICENSE). RimWorld é de propriedade da Ludeon Studios; este projeto não é afiliado a ela e não inclui arquivos do jogo.

## Código sem uso

Mantido no projeto, mas desligado. Pode ser removido.

| Item | Motivo |
| --- | --- |
| `Server/ObsVideo.cs`, `Web/video.js` | Vídeo da tela pelo OBS, substituído pela câmera do colono |
| `WriteTerrain`, `WriteStructures` e `/api/terrain`, `/api/structures` | Mapa em pixels, removido da página |
| `WriteLive` / `pawnobserver_live.json` | Só o vídeo do OBS usava |
| `About/`, `Source/ViewerControlMod.cs` | Primeiro esqueleto |

## Próximos passos

1. Medir e reduzir o custo das listas de tarefas.
2. Reservar cada colono para um único espectador e liberar quando ele sair.
3. Testar comer e dormir como ordens.
4. Só depois, planejar acesso de outras pessoas (login e conexão segura).
