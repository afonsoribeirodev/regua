# Régua

Escolhe onde ouves o som do PC, ajusta-o e controla o volume de cada aplicação. Para Windows 10 e 11.

![Mesa de som da Régua, com faders, luzes de nível e potenciómetros](docs/principal.png)

## Instalar

Descarrega o `Regua-Instalar.exe` na [página de versões](https://github.com/afonsoribeirodev/regua/releases/latest). Há também um zip com a versão portátil, que não precisa de instalação.

Depois de instalada, a Régua atualiza-se sozinha: descarrega a versão nova em segundo plano, confirma que o ficheiro é o que foi publicado e instala-o da próxima vez que abrir. Podes desligar isto nas Definições. A versão portátil só avisa.

A aplicação não está assinada, por isso o Windows pode mostrar o aviso do SmartScreen na primeira vez.

## O que faz

- **Escolher a saída com um clique.** Colunas, fones de fio, fones Bluetooth ou monitor. Com a tecla **+**, o som toca em várias ao mesmo tempo.
- **Uma mesa de som.** Um fader com luzes de nível para cada aplicação, cada saída, o microfone e o volume geral, todos com tecla para silenciar.
- **Equalizador por saída.** Potenciómetros de graves, médios e agudos na própria mesa. Em "Ajustar" há até 16 bandas, duas afinações para comparar e importação de ficheiros do AutoEq e do Equalizer APO.
- **Trocar esquerda e direita**, juntar em mono, acertar o balanço e atrasar uma saída para acertar com outra.
- **As tuas aplicações sempre à mão.** Escolhes quais ficam na mesa, mesmo fechadas; o que mudares aplica-se quando abrirem.
- **O som do telemóvel no PC**, por Bluetooth e sem instalar nada no telemóvel. Precisa do Windows 10, versão 2004, ou mais recente.
- **Saída por aplicação.** Por exemplo, o jogo nos fones e a música nas colunas.
- **Baixar a música durante chamadas**, sozinho, quando a aplicação que escolheres tem som.
- **Combinações guardadas**, para voltares às mesmas saídas e volumes com um clique.
- **Modo noite**, que aproxima os sons baixos dos altos.

| Atalho | O que faz |
| --- | --- |
| Ctrl+Shift+F9 | Liga ou desliga o microfone |
| Ctrl+Shift+F10 | Passa para a saída seguinte |
| Ctrl+Shift+F11 | Silencia tudo |

Os atalhos podem ser mudados nas Definições.

![Equalizador de uma saída](docs/equalizador.png)

## Quem vem do Voicemeeter

As duas aplicações não funcionam ao mesmo tempo, porque o Voicemeeter pode ficar com as saídas só para ele. Se estiver aberto, a Régua mostra o botão "Mudar para a Régua", que copia o equalizador e a troca de canais, fecha o Voicemeeter e assume o som.

## Como funciona

A Régua não instala drivers. Usa uma saída do PC que esteja livre, normalmente a saída digital da placa de som, como ponto de passagem: o Windows envia o som para lá, a Régua capta-o, trata-o e envia-o para as saídas que escolheste. Ao fechar, repõe a saída que estava antes.

- O som chega com um pequeno atraso, de algumas dezenas de milissegundos. Nos fones Bluetooth soma-se ao atraso normal do Bluetooth.
- Se não houver nenhuma saída livre, é preciso uma virtual, como o [VB-CABLE](https://vb-audio.com/Cable/).
- As definições ficam em `%APPDATA%\Regua`. A aplicação não envia dados sobre ti. A única ligação à internet é ao GitHub, para procurar versões novas.

## Compilar

Precisa do SDK do .NET 8.

```powershell
dotnet run --project src/Regua
dotnet test
```

## In English

Régua is a small Windows audio mixer: pick one or more outputs, set per-app and per-device volume, equalise each output and swap left and right. No driver needed. The interface is in Portuguese.

## Licença

[MIT](LICENSE)
