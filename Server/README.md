# Servidor local

Ponte entre o mod PawnObserver e a página do espectador. ASP.NET Core em .NET 8, sem pacotes externos. Visão geral do projeto no [README principal](../README.md).

## Executar

Nesta pasta:

```powershell
dotnet run
```

A página fica em `http://127.0.0.1:5058`. Os arquivos de `../Web` são servidos direto do disco: mudanças na página aparecem ao recarregar, sem reiniciar o servidor. Mudanças no código C# exigem reiniciar.

## Configuração

| Variável de ambiente | Padrão | Efeito |
| --- | --- | --- |
| `PAWNOBSERVER_PORT` | `5058` | Porta. O endereço continua sendo só `127.0.0.1` |
| `PAWNOBSERVER_DIR` | Pasta de dados do RimWorld | Pasta onde ler e gravar os arquivos do mod |

As variáveis `PAWNOBSERVER_OBS_URL`, `PAWNOBSERVER_OBS_SOURCE` e `OBS_WEBSOCKET_PASSWORD` aparecem em `ObsVideo.cs`, que **não está registrado** e não tem efeito.

## Endpoints

| Método e caminho | Uso | Respostas além de 200/204 |
| --- | --- | --- |
| `GET /api/state` | Último estado da colônia | 404 sem dados |
| `POST /api/view/focus?id=` | Marca um colono como assistido; repetir enquanto assiste | 400 id inválido, 403 outra origem, 429 lista cheia (20), 503 |
| `GET /api/view/watched` | Colonos assistidos agora | |
| `GET /api/view/image?id=` | Imagem JPEG do colono | 404 sem imagem nos últimos 3 s, 503 |
| `GET /api/view/status?id=` | Número do quadro e tempos | 404, 503 |
| `GET /api/tasks?id=` | Tarefas disponíveis | 404, 503 |
| `POST /api/order?id=&task=` | Envia uma ordem; devolve o id dela | 400, 403, 409 colono não assistido, 429 menos de 1 s, 503 |
| `GET /api/order/result?id=` | Resultado da última ordem do colono | 404, 503 |
| `GET /api/status` | Diagnóstico: pasta lida e último recebimento | |
| `GET /api/terrain`, `GET /api/structures` | Sem uso desde a remoção do mapa | 404, 503 |

Todos os caminhos que recebem `id` respondem 400 quando ele é inválido. O código 503 significa que o arquivo estava sendo gravado naquele instante; basta repetir.

## Arquivos

| Arquivo | Conteúdo |
| --- | --- |
| `Program.cs` | Configuração e endpoints |
| `Snapshot.cs` | Lê `pawnobserver.json` a cada segundo |
| `WatchList.cs` | Colonos assistidos; cada um expira 3 s após o último pedido |
| `Orders.cs` | Valida o formato das ordens e entrega ao mod, um arquivo por ordem |
| `ObsVideo.cs` | Vídeo pelo OBS, desligado |

## Responsabilidade

O servidor confere apenas o formato e a origem dos pedidos. Quem decide se um colono pode fazer uma tarefa é o mod, com as regras do jogo.
