# Dependências e visão geral

## Objetivo

Permitir que um viewer acompanhe e controle um colono pelo navegador. O RimWorld continua sendo a autoridade sobre o estado do mundo: o navegador envia intenções, e o mod valida e executa as ações permitidas.

## Componentes

| Componente | Responsabilidade | Dependências previstas |
| --- | --- | --- |
| Mod | Descobrir colonos, expor estados permitidos e validar comandos | RimWorld instalado; assemblies `Verse` e `Assembly-CSharp` correspondentes à versão do jogo; ambiente C# compatível com essa versão |
| Servidor local | Gerenciar conexões, sessões e a associação viewer-colono | Runtime .NET e servidor HTTP/WebSocket; ASP.NET Core é uma opção, não está incluído nesta estrutura |
| Interface web | Exibir o colono, seus estados e controles | Navegador moderno; HTML, CSS e JavaScript sem dependências externas no protótipo |
| Transporte | Trocar atualizações e intenções em tempo real | WebSocket; HTTP pode ser usado para obter a lista inicial de colonos |

As versões exatas devem ser definidas depois de confirmar a versão de RimWorld e a plataforma de execução. Não há pacotes NuGet ou bibliotecas JavaScript instalados nesta estrutura inicial.

## Fluxo proposto

1. O mod obtém os colonos disponíveis e os estados necessários para a interface.
2. O servidor local publica a lista e mantém sessões de viewers.
3. O viewer escolhe um colono; o servidor reserva esse controle para impedir sessões concorrentes.
4. A interface envia intenções, por exemplo, mover para uma célula ou interagir com um objeto.
5. O servidor encaminha a intenção ao mod.
6. O mod valida identidade, limites, estado do colono e permissões antes de alterar o jogo.
7. O mod envia atualizações do estado ao servidor, que as transmite ao viewer.

Exemplo ilustrativo de mensagem; o protocolo ainda não está implementado:

```json
{
  "type": "command",
  "pawnId": "id-estavel-do-colono",
  "action": "move",
  "target": { "x": 120, "z": 85 }
}
```

Use um identificador estável do jogo, não o nome visível do colono. O servidor e o mod devem rejeitar mensagens inválidas ou ações não suportadas.

## Requisitos e cuidados

- Executar o servidor apenas na máquina do streamer por padrão.
- Não expor a porta do servidor diretamente à internet; acesso remoto requer autenticação, TLS e uma estratégia de conexão segura.
- Validar todas as ações no mod. Nunca confiar em coordenadas, identificadores ou permissões enviados pelo navegador.
- Definir limites de frequência, tratamento de desconexão e expiração da reserva do colono.
- Enviar somente os dados necessários à interface e evitar expor informações privadas da partida.
- Não executar ações de jogo a partir de callbacks de rede em threads arbitrárias; encaminhar comandos para o contexto seguro de atualização do jogo.

## Próximas etapas

1. Confirmar versões alvo do RimWorld e do .NET.
2. Criar e testar o projeto C# do mod com referências às assemblies da instalação do jogo.
3. Implementar descoberta de colonos e uma API local mínima.
4. Definir o protocolo de mensagens, validação e reserva exclusiva de controle.
5. Implementar o servidor WebSocket e conectar a interface.
6. Adicionar testes para comandos inválidos, desconexões e conflitos de controle.
7. Só então habilitar ações no jogo, começando por movimento e mantendo o mod como autoridade.
