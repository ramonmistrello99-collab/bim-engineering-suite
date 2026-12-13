"""Traduz para português os textos que o IsoGen escreve nos isométricos (estilos de iso do Plant 3D).

Mexe só em TEXTO DE EXIBIÇÃO do IsoConfig.xml de cada estilo (nunca nas chaves):
  - Format="..."            anotações (continua no desenho, ponta livre, acionamento, solda de campo...)
  - Title="..."             títulos das tabelas (lista de materiais, lista de corte...)
  - HeaderDisplayName="..." cabeçalho das colunas  (o Label="..." é a chave que liga a coluna ao DWT: NÃO muda)
  - OperatorTxt, Value="Square cut/Bevel/Screwed..." (tipo de extremidade na lista de corte)
  - East/West/North/South   pontos cardeais das coordenadas (E/W -> L/O)
e grava o PropertyTranslationMapping.xml da pasta Isometric (troca UP/EAST... dos valores de propriedade).

Uso:  python estilo_iso_pt.py <pasta Isometric do projeto> [--estilos Final_A3,Final_A2] [--simular]
Idempotente: rodar de novo não muda nada. Backup .bak_antes_pt na primeira vez (não sobrescreve).
"""
import argparse
import os
import re
import shutil
import sys

# (atributo, texto original exato, texto em português)
TROCAS = [
    # anotações
    ('Format', r"CONT'D FROM\PDWG# {0}\P{1}", r"VEM DO DES.\P{0}\P{1}"),
    ('Format', r"CONT'D ON\PDWG# {0}\P{1}", r"CONTINUA NO DES.\P{0}\P{1}"),
    ('Format', r"CONT'D ON\P{0}\P{1}", r"CONTINUA NA LINHA\P{0}\P{1}"),
    ('Format', r"CONNECTED TO\P{0}\P{1}", r"LIGADO A\P{0}\P{1}"),
    ('Format', r"OPEN END\P{0}", r"PONTA LIVRE\P{0}"),
    ('Format', r"CLOSED\P{0}", r"FECHADO\P{0}"),
    ('Format', r"DRAIN\P", r"DRENO\P"),
    ('Format', r"VENT\P", r"RESPIRO\P"),
    ('Format', r"OPERATOR {0}", r"ACIONAMENTO {0}"),
    ('Format', r"OPERATOR", r"ACIONAMENTO"),
    ('OperatorTxt', r"OPERATOR", r"ACIONAMENTO"),
    ('Format', r"FW", r"SC"),          # solda de campo
    ('Format', r"FFW", r"SCA"),        # solda de campo com ajuste
    ('Format', r"{0} NS", r"DN {0}"),
    ('Format', r"Bend Radius {0}", r"RAIO {0}"),
    ('Format', r"Offset {0}", r"DESLOC. {0}"),
    ('Format', r"Location Point", r"PONTO DE LOCAÇÃO"),
    ('Format', r"REINFORCED", r"REFORÇADO"),
    # títulos das tabelas
    ('Title', "BILL OF MATERIALS", "LISTA DE MATERIAIS"),
    ('Title', "CUT PIECE LIST", "LISTA DE CORTE"),
    ('Title', "ERECTION ITEMS", "ITENS DE MONTAGEM"),
    ('Title', "FABRICATION ITEMS", "ITENS DE FABRICAÇÃO"),
    ('Title', "FIELD WELD LIST", "LISTA DE SOLDAS DE CAMPO"),
    ('Title', "SHOP WELD LIST", "LISTA DE SOLDAS DE OFICINA"),
    ('Title', "SPOOL LIST", "LISTA DE SPOOLS"),
    ('Title', "WELD LIST", "LISTA DE SOLDAS"),
    # tipo de extremidade (lista de corte)
    ('Value', "Square cut", "CORTE RETO"),
    ('Value', "Bevel", "CHANFRADO"),
    ('Value', "Screwed", "ROSCADO"),
    ('Value', "Flanged", "FLANGEADO"),
    ('Value', "Flared", "FLANGE FLARE"),
    # pontos cardeais das coordenadas
    ('East', "E ", "L "),
    ('West', "W ", "O "),
]

# cabeçalhos das colunas (HeaderDisplayName), sem diferenciar maiúsculas
CABECALHOS = {
    'ID': 'ITEM', 'QTY': 'QTD.', 'ND': 'DN', 'SCH/CLASS': 'SCH/CLASSE', 'DESCRIPTION': 'DESCRIÇÃO',
    'LENGTH': 'COMPRIMENTO', 'END1': 'EXTREM. 1', 'END2': 'EXTREM. 2', 'TYPE': 'TIPO',
    'CATEGORY': 'CATEGORIA', 'SPOOLS': 'SPOOLS', 'SPOOL': 'SPOOL', 'WELD': 'SOLDA', 'WELDS': 'SOLDAS',
    'WELD NO': 'Nº SOLDA', 'WELD TYPE': 'TIPO DE SOLDA', 'SIZE': 'DN', 'WEIGHT': 'PESO', 'REMARKS': 'OBS.',
    'SHOP/FIELD': 'OFICINA/CAMPO', 'SPOOL NO': 'Nº SPOOL', 'NO': 'Nº',
}

# valores de propriedade dentro das anotações (ex.: "ACIONAMENTO UP" -> "ACIONAMENTO P/ CIMA")
MAPA_PROPRIEDADES = [
    ('UP', 'P/ CIMA'), ('DOWN', 'P/ BAIXO'), ('EAST', 'P/ LESTE'), ('WEST', 'P/ OESTE'),
    ('NORTH', 'P/ NORTE'), ('SOUTH', 'P/ SUL'),
]


def xml_attr(s):
    return s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;').replace('"', '&quot;')


def traduzir_config(caminho, simular):
    bruto = open(caminho, 'rb').read()
    bom = bruto.startswith(b'\xef\xbb\xbf')
    txt = bruto.decode('utf-8-sig')
    log = []
    novo = txt
    for attr, de, para in TROCAS:
        padrao = re.compile(r'(\s' + attr + r'=")' + re.escape(xml_attr(de)) + r'(")')
        novo, n = padrao.subn(lambda m: m.group(1) + xml_attr(para) + m.group(2), novo)
        if n:
            log.append(f'  {attr}: "{de}" -> "{para}" ({n}x)')
    # carimbo: o campo ESPEC. TUBULAÇÃO (tag NominalSpec) vinha do NominalSpec da linha (vazio no PCF);
    # passa a vir do PIPING-SPEC, que o Plant grava no PCF de cada linha (ex.: PAG-AU150)
    novo, n = re.subn(r'<Attribute Key="Attribute2" Tag="NominalSpec" />',
                      '<Attribute Key="PIPING-SPEC" Tag="NominalSpec" />', novo)
    if n:
        log.append(f'  carimbo: NominalSpec <- PIPING-SPEC ({n}x)')
    # CUTBACK: o símbolo de grau pode estar gravado de jeitos diferentes; troca só o prefixo
    novo, n = re.subn(r'(\sFormat=")CUTBACK TO (\{0\})', r'\1CORTAR CURVA P/ \2', novo)
    if n:
        log.append(f'  Format: "CUTBACK TO {{0}}°" -> "CORTAR CURVA P/ {{0}}°" ({n}x)')
    # lista de corte, extremidade do tubo (PipeConnectionToConditionMap), ensaiado 04/11/2026:
    #   - WS (solda de campo) e WW (solda de oficina) não estavam no mapa: o iso mostrava "WS" cru;
    #   - chave vazia = ponta cuja peça vizinha está no PCF de OUTRA linha (weldolet, redução ou tubo de topo
    #     na continuação) ou ponta livre: saía CORTE RETO, mas nessa tubulação toda continuação é solda de topo.
    #     ATENÇÃO: ponta livre (ex.: bocal de bomba sem ligação definida) também passa a CHANFRADO.
    for chave in ('WS', 'WW'):
        if f'<Item Key="{chave}" ' not in novo:
            novo, n = re.subn(r'(\s*)(<Item Key="BW" Value="[^"]*" />)',
                              lambda m: f'{m.group(1)}{m.group(2)}{m.group(1)}<Item Key="{chave}" Value="CHANFRADO" />', novo, count=1)
            if n:
                log.append(f'  extremidade: {chave} -> CHANFRADO')
    novo, n = re.subn(r'<Item Key="" Value="CORTE RETO" />', '<Item Key="" Value="CHANFRADO" />', novo)
    if n:
        log.append('  extremidade: (vazio, continuação em outra linha) -> CHANFRADO')
    fora = set()

    def cab(m):
        v = m.group(2)
        k = v.strip().upper()
        if k in CABECALHOS:
            return m.group(1) + xml_attr(CABECALHOS[k]) + m.group(3)
        if v not in CABECALHOS.values():
            fora.add(v)
        return m.group(0)
    novo, n = re.subn(r'(\sHeaderDisplayName=")([^"]*)(")', cab, novo)
    log.append(f'  HeaderDisplayName: {n} cabeçalhos vistos')
    if fora:
        log.append('  cabeçalhos SEM tradução: ' + ', '.join(sorted(fora)))
    mudou = novo != txt
    if mudou and not simular:
        bak = caminho + '.bak_antes_pt'
        if not os.path.exists(bak):
            shutil.copy2(caminho, bak)
        open(caminho, 'wb').write((b'\xef\xbb\xbf' if bom else b'') + novo.encode('utf-8'))
    return mudou, log


def gravar_mapa(pasta_iso, simular):
    caminho = os.path.join(pasta_iso, 'PropertyTranslationMapping.xml')
    linhas = ['<?xml version="1.0"?>',
              '<PropertyTranslationMap xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" '
              'xmlns:xsd="http://www.w3.org/2001/XMLSchema" Version="1" Name="Default">',
              '  <!-- BIM Engineering Suite: valores de propriedade em português dentro das anotações do isométrico -->',
              '  <!-- gerado por Plugins/Ferramentas/Plant3D_PAG/estilo_iso_pt.py -->']
    linhas += [f'  <Property Key="{k}" Value="{v}" />' for k, v in MAPA_PROPRIEDADES]
    linhas += ['</PropertyTranslationMap>', '']
    novo = '\r\n'.join(linhas)
    atual = open(caminho, encoding='utf-8-sig').read() if os.path.exists(caminho) else ''
    if atual.replace('\r\n', '\n') == novo.replace('\r\n', '\n'):
        return False
    if not simular:
        if os.path.exists(caminho) and not os.path.exists(caminho + '.bak_antes_pt'):
            shutil.copy2(caminho, caminho + '.bak_antes_pt')
        open(caminho, 'w', encoding='utf-8', newline='').write(novo)
    return True


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('pasta_iso')
    ap.add_argument('--estilos', default='Final_A3,Final_A2')
    ap.add_argument('--simular', action='store_true')
    a = ap.parse_args()
    for est in a.estilos.split(','):
        cfg = os.path.join(a.pasta_iso, est, 'IsoConfig.xml')
        if not os.path.exists(cfg):
            print(f'{est}: IsoConfig.xml não encontrado'); continue
        mudou, log = traduzir_config(cfg, a.simular)
        print(f'{est}: ' + ('alterado' if mudou else 'já estava traduzido') + (' (simulação)' if a.simular else ''))
        print('\n'.join(log))
    m = gravar_mapa(a.pasta_iso, a.simular)
    print('PropertyTranslationMapping.xml: ' + ('gravado' if m else 'já estava igual') + (' (simulação)' if a.simular else ''))


if __name__ == '__main__':
    sys.exit(main())
