# Jump IT Network USB Port

Leva o **câmbio** e o **freio de mão** de um PC (Cliente) para o PC do simulador (Host) pela rede.
Roda ao lado do Parsec; o volante continua indo pelo Parsec, com force feedback.

O app não transfere o USB em si: lê eixos, botões e POV no Cliente e os recria no Host
em um joystick virtual (vJoy). Não há force feedback por ele.

## Instalar

**Download:** pegue o `JumpITUSB-Setup.exe` em [Releases](https://github.com/kadulessa/jump-it-network-usb-port/releases).
Para compilar por conta própria, siga abaixo.

Gere o instalador com `.\build.ps1` (ele baixa o vJoy oficial). Depois rode `dist\JumpITUSB-Setup.exe` em cada PC e marque **Cliente**, **Host** ou os dois.
O instalador não tem assinatura digital, então o Windows pode mostrar o aviso do SmartScreen
("Mais informações" > "Executar assim mesmo").

Quando **Host** está marcado, o instalador cria, por padrão, um **ponto de restauração** antes de alterar o Windows. Se a
Proteção do Sistema estiver desativada, ele pergunta se você quer continuar sem o ponto.

## vJoy no Host

O instalador já traz o [vJoy 2.2.2](https://github.com/BrunnerInnovation/vJoy/releases/tag/v2.2.2.0)
(licença MIT). Ao marcar **Host**, ele instala o driver e cria 3 dispositivos com 6 eixos,
32 botões e 1 POV. Se o vJoy já existir, só cria os dispositivos que faltarem; nesse caso,
confira no **Configure vJoy** se os antigos têm 32 botões.
Desinstalar o app mantém o vJoy, que tem desinstalador próprio.

## Usar

1. No Host, abra o app e clique em **Iniciar host**. Anote o IP mostrado.
2. No Cliente, marque o câmbio e o freio de mão, digite o IP do Host e clique em **Conectar**.
   O primeiro marcado vira o vJoy 1, o segundo o vJoy 2.
3. No jogo, mapeie as marchas e o freio de mão nos dispositivos vJoy.

**Pela internet:** instale o [Tailscale](https://tailscale.com/) nos dois PCs e use o IP do Host
que começa com `100.`. Não abra a porta no roteador: os controles não têm senha nem criptografia.

## Áudio (microfone nos dois sentidos)

Na aba **Áudio**, escolha em cada PC o microfone e onde tocar o que chega.

1. No **Host**, deixe o IP vazio e clique em **Ligar áudio**. Aparece um código de 6 dígitos.
2. No **Cliente**, digite o IP do Host e o código, e clique em **Ligar áudio**.

Para o jogo ou o Discord usarem a voz recebida como microfone, instale o
[VB-CABLE](https://vb-audio.com/Cable/) no PC que recebe, escolha **CABLE Input** como saída
no app e **CABLE Output** como microfone no jogo.

- Use fone de ouvido: não há cancelamento de eco.
- O áudio usa a porta UDP 27501, cerca de 800 kbps por sentido, e não é criptografado.
  Pela internet, use o Tailscale.

## Pontos de atenção

- Se o jogo no Host também enxergar o câmbio ou o freio como gamepad do Parsec, desative-os
  no Parsec do Cliente, senão eles ocupam uma das duas vagas.
- Se o câmbio e o freio tiverem o mesmo código USB (mesmo `VID:PID`), confira a ordem
  (vJoy 1 e 2) depois de reconectar os cabos.
- Se o sinal parar por meio segundo, o Host solta todos os botões e eixos.
- Minimizar com uma conexão ativa esconde o app na bandeja do sistema.

## Desenvolver

```powershell
.\build.ps1   # gera o app e o instalador em dist\
.\test.ps1    # teste de rede local com controle e vJoy simulados
```

Usa apenas o compilador C# que já vem no Windows.

## Licença

[MIT](LICENSE). O instalador inclui o vJoy, também sob licença MIT (Copyright (c) 2017 Shaul Eizikovich).
