# NexoVideo

## Publicação: sempre as duas marcas (decisão do Gustavo, 18/12/2026)
- O NexoVideo tem duas versões com o mesmo código: **Nexotool** (site Nexotool, licença pelo site) e **Datarestore** (uso interno, fora do site). As duas têm atualização automática.
- Toda vez que uma versão nova for compilada para publicar, em qualquer conversa, publique **as duas**, sem perguntar ao Gustavo: suba a versão (`<Version>` em `Directory.Build.props`, sempre X.Y.Z), mescle, e rode **Actions > Publicar no site Nexotool** com "publicar" marcado (`gh api -X POST repos/gustavotoigo-max/NexoVideo/actions/workflows/publicar-nexotool.yml/dispatches -f ref=main -F 'inputs[publicar]=true'`, ou peça ao Gustavo para clicar se a API recusar). O job `datarestore` (`publicar-datarestore.yml`) publica a Datarestore em seguida: release `vX.Y.Z` neste repositório com `NexoVideo-Setup.exe` (de onde ela se atualiza).
- Nunca publicar só uma marca. Se uma falhar, corrija e publique a que faltou. No fim, passe ao Gustavo os links de download das duas.
