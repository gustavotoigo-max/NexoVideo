# Ofusca os assemblies de uma pasta publicada (só na versão Nexotool, antes de gerar o instalador).
#
#   ./padrao/csharp/ofuscar.ps1 -Pasta app -Arquivos HexCompare.dll, MarcaUi.WinForms.dll
#
# Usa o Obfuscar (código aberto, https://github.com/obfuscar/obfuscar): renomeia tipos e membros privados
# e internos e esconde os textos fixos (strings) do código. A API pública continua com os nomes originais,
# para não quebrar WinForms, WPF (XAML) nem a serialização JSON. Não impede um cracker determinado, mas
# deixa o código bem mais difícil de ler e alterar em ferramentas como dnSpy/ILSpy.
#
# O mapa de nomes (Mapping.txt, para entender relatórios de erro) fica em -Mapa, fora da pasta publicada:
# nunca vai para o instalador.
param(
    [Parameter(Mandatory)][string]$Pasta,
    [Parameter(Mandatory)][string[]]$Arquivos,
    [string]$Mapa = (Join-Path ([IO.Path]::GetTempPath()) "ofuscar-mapa")
)
$ErrorActionPreference = 'Stop'
# chamado por pwsh -File, a lista chega como um texto só ("a.dll,b.dll")
$Arquivos = @($Arquivos | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })

# Versão fixa: a 2.2.47 roda em .NET 8, 9 e 10.
$VersaoObfuscar = '2.2.47'
$ferramentas = Join-Path ([IO.Path]::GetTempPath()) "obfuscar-$VersaoObfuscar"
$exe = Join-Path $ferramentas $(if ($IsWindows -or $env:OS -eq 'Windows_NT') { 'obfuscar.console.exe' } else { 'obfuscar.console' })
if (-not (Test-Path $exe)) {
    dotnet tool install Obfuscar.GlobalTool --version $VersaoObfuscar --tool-path $ferramentas | Out-Host
    if ($LASTEXITCODE) { throw "Não foi possível instalar o Obfuscar $VersaoObfuscar." }
}

$entrada = (Resolve-Path $Pasta).Path
$saida = Join-Path ([IO.Path]::GetTempPath()) ("ofuscar-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $saida, $Mapa | Out-Null

$modulos = foreach ($a in $Arquivos) {
    $caminho = Join-Path $entrada $a
    if (-not (Test-Path $caminho)) { throw "Não encontrei $caminho para ofuscar." }
    "  <Module file=`"$([Security.SecurityElement]::Escape($caminho))`" />"
}
$config = Join-Path $saida 'obfuscar.xml'
@"
<?xml version='1.0'?>
<Obfuscator>
  <Var name="InPath" value="$([Security.SecurityElement]::Escape($entrada))" />
  <Var name="OutPath" value="$([Security.SecurityElement]::Escape($saida))" />
  <Var name="KeepPublicApi" value="true" />
  <Var name="HidePrivateApi" value="true" />
  <Var name="HideStrings" value="true" />
  <Var name="RenameProperties" value="true" />
  <Var name="RenameEvents" value="true" />
  <Var name="RenameFields" value="true" />
  <Var name="UseUnicodeNames" value="false" />
  <Var name="OptimizeMethods" value="true" />
  <Var name="SuppressIldasm" value="true" />
  <AssemblySearchPath path="$([Security.SecurityElement]::Escape($entrada))" />
$($modulos -join "`n")
</Obfuscator>
"@ | Set-Content -Encoding UTF8 $config

& $exe $config | Out-Host
if ($LASTEXITCODE) { throw "O Obfuscar falhou." }

foreach ($a in $Arquivos) {
    $novo = Join-Path $saida $a
    if (-not (Test-Path $novo)) { throw "O Obfuscar não gerou $a." }
    Copy-Item $novo (Join-Path $entrada $a) -Force
    # o .pdb original não corresponde mais ao assembly ofuscado
    $pdb = Join-Path $entrada ([IO.Path]::ChangeExtension($a, '.pdb'))
    if (Test-Path $pdb) { Remove-Item $pdb -Force }
}
if (Test-Path (Join-Path $saida 'Mapping.txt')) { Copy-Item (Join-Path $saida 'Mapping.txt') (Join-Path $Mapa 'Mapping.txt') -Force }
Remove-Item -Recurse -Force $saida
"Ofuscados: $($Arquivos -join ', ')"
