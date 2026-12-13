# -*- coding: utf-8 -*-
"""
Listas de engenharia da tubulação a partir dos PCFs das linhas (os mesmos que geram os isométricos):
  <prefixo>-LL-001  Lista de linhas
  <prefixo>-LM-001  Lista de materiais consolidada (MTO), por linha, com peso
  <prefixo>-LS-001  Lista de soldas e juntas, com critérios de exame (END) da ASME B31.3
  <prefixo>-NG-001  Notas gerais de fabricação, montagem, inspeção e teste
  <prefixo>-ES-001  Escopo de fornecimento e serviços (quantidades do modelo, incluído, pendente)
Cada lista sai em PDF (A4, cabeçalho BIM Engineering Suite, numeração de folhas) e em CSV (UTF-8 com BOM, separador ";",
abre direto no Excel).

Uso: python listas_tubulacao.py <pasta saída> --pcf <arq.pcf>... --prefixo PRJ0001-700-TUB --rev A --data dd/mm/aaaa
        --logo <png> --projeto ... --titulo ... [--spec PAG-AU150] [--servico "ÁGUA DE SERVIÇO"]
        [--pressao "A DEFINIR"] [--temperatura "A DEFINIR"] [--revdesc "EMITIDO PARA APROVAÇÃO"]
"""
import argparse
import collections
import csv
import json
import math
import os
import re

import sys  # noqa: E402
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))   # pag_projeto.py ao lado (python -I)
from pag_projeto import cfg, faixa, principal, curto, area  # noqa: E402
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import matplotlib.image as mpimg
from matplotlib.backends.backend_pdf import PdfPages


# ------------------------------------------------------------------ leitura dos PCFs
def ler_pcf(caminho):
    linha = os.path.basename(caminho)[:-4]
    comps, cur = [], None
    for raw in open(caminho, encoding='utf-8-sig', errors='replace'):
        s = raw.rstrip('\n')
        if not s.strip():
            continue
        if not s.startswith(' '):
            cur = {'tipo': s.strip(), 'ep': [], 'item': '', 'desc': '', 'sk': '', 'cont': False, 'peso': 0.0, 'cat': ''}
            comps.append(cur)
            continue
        if cur is None:
            continue
        v = s.split()
        k = v[0]
        if k in ('END-POINT', 'BRANCH1-POINT', 'CO-ORDS', 'CENTRE-POINT'):
            dn = float(v[4]) if len(v) > 4 and re.match(r'^[\d.]+$', v[4]) else 0.0
            cur['ep'].append((float(v[1]), float(v[2]), float(v[3]), dn, k, v[5] if len(v) > 5 else ''))
        elif k == 'ITEM-CODE':
            cur['item'] = v[1]
        elif k == 'ITEM-DESCRIPTION':
            cur['desc'] = s.split(None, 1)[1].strip()
        elif k == 'SKEY':
            cur['sk'] = v[1]
        elif k == 'CONTINUATION':
            cur['cont'] = True
        elif k == 'WEIGHT':
            cur['peso'] = float(v[1])
        elif k in ('FABRICATION-ITEM', 'ERECTION-ITEM'):
            cur['cat'] = k
    return linha, comps


# Peso pela spec (06/11/2026): o WEIGHT dos PCFs do Plant não é confiável - na Rev 0 do PRJ0001 o tubo 3" saiu com
# ~2,5 kg/m (real 11,3) e num dia o Plant gravou as conexões em LIBRAS sem converter. Com --spec-arquivo, o peso vem da
# spec: conexões = Weight x WeightUnit, tubos = LinearWeight x LinearWeightUnit x comprimento. Peça fora da spec ou
# unidade desconhecida: fica o WEIGHT do PCF.
UN_PESO = {'LB': 0.45359237, 'KG': 1.0, 'KGS': 1.0}
UN_LIN = {'LB/FT': 0.45359237 / 0.3048, 'KG/M': 1.0}


def pesos_spec(arquivo):
    import sqlite3
    c = sqlite3.connect(f'file:{arquivo}?mode=ro', uri=True)
    r = {}
    for code, w, wu, lw, lwu in c.execute(
            "select e.ItemCode, e.Weight, e.WeightUnit, p.LinearWeight, p.LinearWeightUnit "
            "from EngineeringItems e left join Pipe p on p.PnPID = e.PnPID where e.ItemCode is not null"):
        if lw and (lwu or '').upper() in UN_LIN:
            r[code] = ('m', lw * UN_LIN[lwu.upper()])          # kg por metro
        elif w and (wu or '').upper() in UN_PESO:
            r[code] = ('pc', w * UN_PESO[wu.upper()])          # kg por peça
    return r


def aplicar_pesos(linhas, tab):
    n = 0
    for comps in linhas.values():
        for c in comps:
            t = tab.get(c['item'])
            if not t:
                continue
            if t[0] == 'm':
                if c['tipo'] == 'PIPE' and len(c['ep']) >= 2:
                    c['peso'] = math.dist(c['ep'][0][:3], c['ep'][1][:3]) / 1000 * t[1]
                    n += 1
            else:
                c['peso'] = t[1]
                n += 1
    return n


def pol(d):
    return {1.0: '1"', 2.0: '2"', 3.0: '3"'}.get(d, f'{d:g}"')


def frac(d):
    """DN em fração (3/4", 1 1/2") - lista de linhas, 06/11/2026"""
    return {0.5: '1/2"', 0.75: '3/4"', 1.0: '1"', 1.25: '1 1/4"', 1.5: '1 1/2"', 2.0: '2"', 2.5: '2 1/2"', 3.0: '3"',
            4.0: '4"', 6.0: '6"'}.get(d, f'{d:g}"')


def quebra(texto, n):
    """quebra cada linha do texto em pedaços de até n caracteres (por palavra), para caber na coluna da tabela"""
    import textwrap
    return '\n'.join(p for l in str(texto).split('\n') for p in (textwrap.wrap(l, n) or ['']))


def dn_item(c):
    ds = sorted({e[3] for e in c['ep'] if e[3] > 0}, reverse=True)
    return ' x '.join(frac(d) for d in ds) if ds else ''


# ------------------------------------------------------------------ documento PDF (A4)
class Doc:
    def __init__(self, a, numero, titulo_doc, paisagem=True):
        self.a, self.numero, self.titulo_doc = a, numero, titulo_doc
        self.W, self.H = (297, 210) if paisagem else (210, 297)
        self.paginas = []

    def nova(self):
        fig = plt.figure(figsize=(self.W / 25.4, self.H / 25.4))
        ax = fig.add_axes([0, 0, 1, 1])
        ax.set_xlim(0, self.W); ax.set_ylim(0, self.H); ax.axis('off')
        W, H = self.W, self.H
        ax.add_patch(plt.Rectangle((10, 10), W - 20, H - 20, fill=False, lw=1.0))
        ww = 0.0
        if self.a.logo and os.path.exists(self.a.logo):
            img = mpimg.imread(self.a.logo)
            hh = 11.0
            ww = hh * img.shape[1] / img.shape[0]
            ax.imshow(img, extent=(W - 12 - ww, W - 12, H - 23.5, H - 23.5 + hh), zorder=2)
        # título do documento: reduz a fonte até caber entre a margem e o logo (A4 em pé)
        tt = ax.text(14, H - 17, self.titulo_doc, fontsize=13, fontweight='bold', va='center')
        livre = W - 12 - ww - 8 - 14
        larg = tt.get_window_extent(renderer=fig.canvas.get_renderer()).width / fig.dpi * 25.4
        if larg > livre:
            tt.set_fontsize(max(8.0, 13 * livre / larg))
        ax.text(14, H - 23, f'Nº {self.numero}   -   REV. {self.a.rev}   -   {self.a.data}', fontsize=8, va='center')
        ax.plot([10, W - 10], [H - 27, H - 27], 'k-', lw=0.6)
        ax.text(14, H - 31.5, 'PROJETO:', fontsize=6.5, va='center')
        ax.text(31, H - 31.5, self.a.projeto, fontsize=8, va='center')
        ax.text(14, H - 36.5, 'TÍTULO:', fontsize=6.5, va='center')
        ax.text(31, H - 36.5, self.a.titulo, fontsize=8, va='center')
        ax.plot([10, W - 10], [H - 40, H - 40], 'k-', lw=0.6)
        self.paginas.append((fig, ax))
        return ax

    def salvar(self, caminho):
        n = len(self.paginas)
        with PdfPages(caminho) as pdf:
            for i, (fig, ax) in enumerate(self.paginas, 1):
                ax.text(self.W - 14, 14, f'FOLHA {i} DE {n}', fontsize=7, ha='right', va='center')
                ax.text(14, 14, f'{self.numero}   REV. {self.a.rev}', fontsize=7, va='center')
                ax.text(self.W / 2, 14, 'BIM Engineering Suite', fontsize=7, ha='center', va='center', color='0.3')
                pdf.savefig(fig)
                plt.close(fig)


def tabela(doc, colunas, linhas, notas=(), fs=7.0, alt=6.0, titulo_tab=''):
    """colunas: [(rótulo, largura mm, alinhamento 'l'/'c'/'r')]; linhas: listas de textos (\\n = 2 linhas)."""
    W, H = doc.W, doc.H
    x0, x1 = 10, W - 10
    soma = sum(c[1] for c in colunas)
    fat = (x1 - x0) / soma
    xs = [x0]
    for c in colunas:
        xs.append(xs[-1] + c[1] * fat)
    i = 0
    while True:
        ax = doc.nova()
        y = H - 40
        if titulo_tab:
            ax.text(14, y - 2, titulo_tab, fontsize=8.5, fontweight='bold', va='center')
            y -= 6
        ytop = y
        hcab = alt * 1.6
        for j, (rot, larg, al) in enumerate(colunas):
            ax.text((xs[j] + xs[j + 1]) / 2, y - hcab / 2, rot, fontsize=fs, fontweight='bold', ha='center', va='center')
        y -= hcab
        ax.plot([x0, x1], [y, y], 'k-', lw=0.6)
        while i < len(linhas):
            r = linhas[i]
            nl = max(str(t).count('\n') + 1 for t in r)
            h = alt * (1 + 0.75 * (nl - 1))
            if y - h < 22 + (6 * len(notas) + 8 if i == len(linhas) - 1 and notas else 0):
                break
            for j, (rot, larg, al) in enumerate(colunas):
                t = str(r[j])
                xa = {'l': xs[j] + 1.5, 'c': (xs[j] + xs[j + 1]) / 2, 'r': xs[j + 1] - 1.5}[al]
                ax.text(xa, y - h / 2, t, fontsize=fs, ha={'l': 'left', 'c': 'center', 'r': 'right'}[al], va='center' if '\n' in t else 'center_baseline',
                        fontweight='bold' if r[0] == 'TOTAL' else 'normal', linespacing=1.15)
            y -= h
            ax.plot([x0, x1], [y, y], color='0.6' if i < len(linhas) - 1 else 'k', lw=0.3 if i < len(linhas) - 1 else 0.6)
            i += 1
        for x in xs[1:-1]:
            ax.plot([x, x], [y, ytop], 'k-', lw=0.4)
        ax.plot([x0, x1], [ytop, ytop], 'k-', lw=0.6)
        if i >= len(linhas):
            yy = y - 6
            for t in notas:
                ax.text(14, yy, t, fontsize=6.8, va='center', fontweight='bold' if t.isupper() and len(t) < 30 else 'normal')
                yy -= 4.6
            break


def gravar_csv(caminho, cab, linhas):
    with open(caminho, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f, delimiter=';')
        w.writerow(cab)
        for r in linhas:
            w.writerow([str(x).replace('\n', ' ') for x in r])


# ------------------------------------------------------------------ análise
def juntas(comps):
    """Juntas da linha por tipo e DN: soldas de topo / encaixe / derivação (olet no tubo) e juntas roscadas.
    A divisão oficina/campo não sai daqui: o IsoGen acrescenta soldas de campo nas divisas de spool; ela é
    contada nos próprios isométricos (marcas SC) e entra por --campo."""
    pos = collections.defaultdict(list)
    for c in comps:
        for e in c['ep']:
            pos[tuple(round(v, 0) for v in e[:3])].append((c, e))
    cont = collections.Counter()
    for c in comps:
        if c['tipo'] == 'WELD' and c['ep'] and not c['cont']:
            p = tuple(round(v, 0) for v in c['ep'][0][:3])
            tipos = {e[5] for cc, e in pos[p] if cc is not c and e[5]}
            dn = frac(c['ep'][0][3])
            if c['sk'] == 'SC' or tipos == {'SC'}:
                cont[('JUNTA ROSCADA (BSP)', dn)] += 1
                continue
            cont[('SOLDA DE ENCAIXE' if 'SW' in tipos else 'SOLDA DE TOPO', dn)] += 1
        if c['tipo'] == 'OLET' and not c['cont']:
            m = re.search(r'(\d)X\d', c['item'])   # PAG-SOCKOLET-2X1: tubo de 2"
            cont[('SOLDA DE DERIVAÇÃO (OLET NO TUBO)', pol(float(m.group(1))) if m else '?')] += 1
    return cont


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('saida')
    ap.add_argument('--pcf', nargs='+', required=True)
    ap.add_argument('--prefixo', required=True)
    ap.add_argument('--rev', default='A')
    ap.add_argument('--revdesc', default='EMITIDO PARA APROVAÇÃO')
    ap.add_argument('--data', default='')
    ap.add_argument('--logo')
    ap.add_argument('--projeto', default='')
    ap.add_argument('--titulo', default='')
    ap.add_argument('--spec', default='PAG-AU150')
    ap.add_argument('--servico', default='ÁGUA DE SERVIÇO')
    ap.add_argument('--pressao', default='A DEFINIR')
    ap.add_argument('--temperatura', default='A DEFINIR')
    ap.add_argument('--folhas', default='', help='folhas por isométrico: 700-AUG-001=12,700-AUG-002=5,...')
    ap.add_argument('--campo', default='', help='soldas de campo por linha contadas nos isométricos: 700-AUG-001=29,...')
    ap.add_argument('--spools', default='', help='desenhos de spool por linha: 700-AUG-001=48,...')
    ap.add_argument('--desenhos', default='', help='números dos desenhos: PL=...;CE=...;IG=... (separador ;)')
    ap.add_argument('--spec-arquivo', default='', help='.pspc da spec: peso das peças e dos tubos vem dela (não do PCF)')
    a = ap.parse_args()
    os.makedirs(a.saida, exist_ok=True)
    folhas = dict(x.split('=') for x in a.folhas.split(',') if '=' in x)

    linhas = {}
    for f in a.pcf:
        n, comps = ler_pcf(f)
        linhas[n] = comps
    if a.spec_arquivo and os.path.exists(a.spec_arquivo):
        print(f'peso pela spec: {aplicar_pesos(linhas, pesos_spec(a.spec_arquivo))} componentes ({os.path.basename(a.spec_arquivo)})')
    nomes = sorted(linhas)
    rev = f'REV{a.rev}'
    # Sistema 100% roscado (PRJ0001 ar comprimido, spec galvanizada BSP, 06/11/2026): só juntas roscadas no modelo, nenhuma
    # solda. Os textos de LL, LS e NG eram de rede soldada de água (A106/B16.9, chanfro, camlock, flushing, bomba) e saíam
    # errados; com roscado=True saem os textos de rede roscada. A rede de água (PRJ0001) continua igual.
    _jt = collections.Counter()
    for n in nomes:
        _jt.update(juntas(linhas[n]))
    roscado = bool(_jt) and all(k[0].startswith('JUNTA') for k in _jt)
    galv = 'GALV' in a.spec.upper()
    fluido = cfg().get('fluido', 'ÁGUA')

    def k3(e):
        return (round(e[0]), round(e[1]), round(e[2]))

    def pontos_uso(comps):
        # água: engate camlock. Roscado: válvula com uma extremidade na ponta livre (END-POSITION-NULL do PCF)
        if not roscado:
            return sum(1 for c in comps if c['item'].startswith('PAG-CAMLOCK') and not c['cont'])
        livres = {k3(e) for c in comps if c['tipo'] == 'END-POSITION-NULL' for e in c['ep']}
        return sum(1 for c in comps if c['tipo'] == 'VALVE' and not c['cont'] and any(k3(e) in livres for e in c['ep']))

    # ---------------- LL: lista de linhas
    ll = []
    for n in nomes:
        comps = linhas[n]
        pipes = [c for c in comps if c['tipo'] == 'PIPE' and not c['cont'] and len(c['ep']) >= 2]
        comp_m = sum(math.dist(c['ep'][0][:3], c['ep'][1][:3]) for c in pipes) / 1000
        dns = sorted({e[3] for c in pipes for e in c['ep'] if e[3] > 0})
        pu = pontos_uso(comps)
        ini = next((c for c in comps if c['tipo'] == 'END-CONNECTION-PIPELINE'), None)
        if n == principal(nomes):
            origem = cfg()['origemSistema'].replace(' (', '\n(', 1)
            fx = faixa([x for x in nomes if x != n])
            destino = (f'LINHAS {fx.split(" A ")[0]}\nA {fx.split(" A ")[1]} E PONTOS DE USO' if ' A ' in fx
                       else (f'LINHA {fx}\nE PONTOS DE USO' if fx else 'PONTOS DE USO'))
        else:
            origem = principal(nomes) if ini else '-'
            destino = 'PONTOS DE USO'
        # 06/11/2026 (usuário, PRJ0001): sem as colunas SPEC, P. PROJETO, T. PROJETO e P. TESTE (iguais em todas as linhas e
        # ilegíveis na folha) - spec, pressão e temperatura vão numa nota; DN em fração; textos longos quebrados em linhas
        ll.append([n, ' / '.join(frac(d) for d in dns), quebra(a.servico, 28), quebra(cfg()['fluido'], 16),
                   quebra(origem, 36), quebra(destino, 34), 'NÃO', f'{comp_m:.1f}', str(pu), f'{n} ({folhas.get(n, "?")} FL.)'])
    tot_m = sum(float(r[7]) for r in ll)
    tot_pu = sum(int(r[8]) for r in ll)
    ll.append(['TOTAL', '', '', '', '', '', '', f'{tot_m:.1f}', str(tot_pu), ''])
    cols = [('LINHA', 22, 'l'), ('DN', 20, 'c'), ('SERVIÇO', 36, 'c'), ('FLUIDO', 22, 'c'),
            ('ORIGEM', 56, 'l'), ('DESTINO', 44, 'l'), ('ISOL.', 10, 'c'), ('COMPR.\nTUBO (m)', 15, 'r'), ('PONTOS\nDE USO', 13, 'c'),
            ('ISOMÉTRICO', 32, 'l')]
    num = f'{a.prefixo}-LL-001'
    d = Doc(a, num, 'LISTA DE LINHAS')
    geral = (f'TODAS AS LINHAS: ESPECIFICAÇÃO DE TUBULAÇÃO {a.spec}; PRESSÃO {a.pressao}; TEMPERATURA {a.temperatura}.')
    tabela(d, cols, ll, notas=[
        'NOTAS',
        geral,
        '1. PRESSÃO E TEMPERATURA DE PROJETO A DEFINIR PELO CLIENTE. TESTE (ASME B31.3): HIDROSTÁTICO (345.4) = 1,5 x P. PROJETO OU PNEUMÁTICO (345.5) = 1,1 x P. PROJETO,',
        '    CONFORME PROCEDIMENTO APROVADO PELO CLIENTE.',
        f'2. CATEGORIA DE FLUIDO (ASME B31.3) A CONFIRMAR COM AS CONDIÇÕES DE PROJETO ({fluido}: CATEGORIA D SE NÃO INFLAMÁVEL, NÃO TÓXICO, P <= 1035 kPa E -29 °C <= T <= 186 °C).',
        '3. COMPRIMENTO = SOMA DOS TUBOS RETOS DA LINHA (SEM CONEXÕES). PONTO DE USO = VÁLVULA ESFERA NA PONTA LIVRE DA DESCIDA (ROSCA BSP), CONFORME ISOMÉTRICOS.',
        '4. ISOLAMENTO TÉRMICO: NÃO PREVISTO. PINTURA CONFORME ESPECIFICAÇÃO DE PINTURA DO CLIENTE.'] if roscado else [
        'NOTAS',
        geral,
        '1. PRESSÃO E TEMPERATURA DE PROJETO A DEFINIR PELO CLIENTE; A PRESSÃO DE TESTE HIDROSTÁTICO (ASME B31.3, 345.4) SERÁ 1,5 x A PRESSÃO DE PROJETO.',
        '2. CATEGORIA DE FLUIDO (ASME B31.3) A CONFIRMAR COM AS CONDIÇÕES DE PROJETO (ÁGUA: CATEGORIA D SE P <= 1035 kPa E -29 °C <= T <= 186 °C).',
        f'3. COMPRIMENTO = SOMA DOS TUBOS RETOS DA LINHA (SEM CONEXÕES). PONTO DE USO = VÁLVULA ESFERA 1" + ENGATE RÁPIDO CAMLOCK 1" TIPO F (ROSCA MACHO, DIRETO NA VÁLVULA).',
        '4. ISOLAMENTO TÉRMICO: NÃO PREVISTO. PINTURA CONFORME ESPECIFICAÇÃO DE PINTURA DO CLIENTE.'])
    d.salvar(os.path.join(a.saida, f'{num}_{rev}.pdf'))
    gravar_csv(os.path.join(a.saida, f'{num}_{rev}.csv'), [c[0].replace('\n', ' ') for c in cols], ll)

    # ---------------- LM: lista de materiais consolidada
    mat = collections.OrderedDict()
    ordem = {'PIPE': 1, 'ELBOW': 2, 'TEE': 3, 'REDUCER-CONCENTRIC': 4, 'OLET': 5, 'COUPLING': 6, 'VALVE': 7, 'UNION': 8}
    for n in nomes:
        for c in linhas[n]:
            if c['cont'] or not c['item'] or c['tipo'] == 'WELD':
                continue
            k = c['item']
            m = mat.setdefault(k, {'tipo': c['tipo'], 'desc': c['desc'], 'dn': dn_item(c), 'q': collections.Counter(), 'peso': 0.0})
            if c['tipo'] == 'PIPE' and len(c['ep']) >= 2:
                m['q'][n] += math.dist(c['ep'][0][:3], c['ep'][1][:3]) / 1000
            else:
                m['q'][n] += 1
            m['peso'] += c['peso']
    lm = []
    itens = sorted(mat.items(), key=lambda kv: (ordem.get(kv[1]['tipo'], 9), kv[0]))
    peso_tot = 0.0
    for i, (k, m) in enumerate(itens, 1):
        un = 'm' if m['tipo'] == 'PIPE' else 'pç'
        fmt = (lambda v: f'{v:.1f}' if v else '') if un == 'm' else (lambda v: f'{v:.0f}' if v else '')
        tot = sum(m['q'].values())
        desc = m['desc']
        # quebra a descrição em até 3 linhas de ~62 caracteres
        partes, lin = [], ''
        for w in desc.split():
            if len(lin) + len(w) + 1 > 58:
                partes.append(lin)
                lin = w
            else:
                lin = (lin + ' ' + w).strip()
        partes.append(lin)
        # peso com 1 casa (06/11/2026: em kg inteiro, 1 tê de 3/4" de 212 g saía "0")
        lm.append([str(i), k, '\n'.join(partes[:4]), m['dn'], un] + [fmt(m['q'].get(n, 0)) for n in nomes] + [fmt(tot), f'{m["peso"]:.1f}'])
        peso_tot += m['peso']
    lm.append(['TOTAL', '', '', '', ''] + [''] * len(nomes) + ['', f'{peso_tot:.1f}'])
    # CÓDIGO e DN mais largos (06/11/2026: "PAG-GB-VALV-ESFERA-TRIP-0P75" e "1 1/2" x 3/4"" invadiam a coluna vizinha)
    cols = [('ITEM', 8, 'c'), ('CÓDIGO', 42, 'l'), ('DESCRIÇÃO', 84, 'l'), ('DN', 21, 'c'), ('UN.', 7, 'c')] + \
           [(curto(n), 11, 'r') for n in nomes] + [('TOTAL', 13, 'r'), ('PESO\n(kg)', 11, 'r')]
    num = f'{a.prefixo}-LM-001'
    d = Doc(a, num, 'LISTA DE MATERIAIS (MTO)')
    tabela(d, cols, lm, fs=6.2, alt=5.2, notas=[
        'NOTAS',
        '1. QUANTIDADES LÍQUIDAS DO MODELO 3D (PLANT 3D) E DOS ISOMÉTRICOS, SEM SOBRA. PARA COMPRA, ACRESCENTAR SOBRA DE TUBO E CONEXÕES CONFORME PRÁTICA DO CLIENTE.',
        f'2. MATERIAIS CONFORME ESPECIFICAÇÃO {a.spec}. PESO = PESO NOMINAL DOS COMPONENTES (TUBO VAZIO)' + (';' if galv else '.'),
        *(['    TUBO: PESO TEÓRICO DA ABNT NBR 5580 (A GALVANIZAÇÃO ACRESCENTA CERCA DE 3%); CONEXÕES: CATÁLOGO TUPY (GALV.); VÁLVULAS: REFERÊNCIA DE MERCADO.']
          if galv else []),
        '3. SUPORTES, PARAFUSOS E JUNTAS: NÃO INCLUÍDOS (SEM FLANGES NO SISTEMA; SUPORTAÇÃO CONFORME PROJETO DE SUPORTES).'])
    d.salvar(os.path.join(a.saida, f'{num}_{rev}.pdf'))
    gravar_csv(os.path.join(a.saida, f'{num}_{rev}.csv'), [c[0].replace('\n', ' ') for c in cols], lm)

    # ---------------- LS: soldas e juntas
    campo = {k: int(v) for k, v in (x.split('=') for x in a.campo.split(',') if '=' in x)}
    tot = collections.Counter()
    porlinha = {}
    for n in nomes:
        porlinha[n] = juntas(linhas[n])
        tot.update(porlinha[n])
    ordem_j = {'SOLDA DE TOPO': 1, 'SOLDA DE ENCAIXE': 2, 'SOLDA DE DERIVAÇÃO (OLET NO TUBO)': 3, 'JUNTA ROSCADA (BSP)': 9}
    chaves = sorted(tot, key=lambda k: (ordem_j.get(k[0], 5), k[1]))
    ls = []
    for k in chaves:
        if k[0].startswith('JUNTA'):
            continue
        ls.append([k[0], k[1]] + [str(porlinha[n].get(k, '')) for n in nomes] + [str(tot[k])])
    sol_l = {n: sum(v for k, v in porlinha[n].items() if not k[0].startswith('JUNTA')) for n in nomes}
    soldas = sum(sol_l.values())
    topo = sum(v for k, v in tot.items() if k[0] == 'SOLDA DE TOPO')
    ls.append(['TOTAL DE SOLDAS', ''] + [str(sol_l[n]) for n in nomes] + [str(soldas)])
    if campo and not roscado:
        ls.append(['   - DE CAMPO (SC NOS ISOMÉTRICOS)', ''] + [str(campo.get(n, 0)) for n in nomes] + [str(sum(campo.get(n, 0) for n in nomes))])
        ls.append(['   - DE OFICINA', ''] + [str(sol_l[n] - campo.get(n, 0)) for n in nomes] + [str(soldas - sum(campo.get(n, 0) for n in nomes))])
    for k in chaves:
        if k[0].startswith('JUNTA'):
            ls.append([k[0], k[1]] + [str(porlinha[n].get(k, '')) for n in nomes] + [str(tot[k])])
    if roscado:
        jl = {n: sum(v for k, v in porlinha[n].items() if k[0].startswith('JUNTA')) for n in nomes}
        ls.append(['TOTAL DE JUNTAS ROSCADAS', ''] + [str(jl[n]) for n in nomes] + [str(sum(jl.values()))])
    cols = [('TIPO DE JUNTA', 70, 'l'), ('DN', 12, 'c')] + [(curto(n), 13, 'r') for n in nomes] + [('TOTAL', 15, 'r')]
    num = f'{a.prefixo}-LS-001'
    d = Doc(a, num, 'LISTA DE SOLDAS E JUNTAS - EXAMES (END)')
    tabela(d, cols, ls, notas=[
        'NOTAS',
        '1. SISTEMA 100% ROSCADO (BSP, ABNT NBR NM ISO 7-1): SEM SOLDAS. JUNTAS POR LINHA E DN A PARTIR DO MODELO 3D (CADA EXTREMIDADE ROSQUEADA EM',
        '    CONEXÃO, VÁLVULA OU UNIÃO = 1 JUNTA). AJUSTES DE MONTAGEM PELAS UNIÕES, NAS POSIÇÕES DOS ISOMÉTRICOS.',
        f'2. VEDANTE DE ROSCA COMPATÍVEL COM {fluido} (FITA PTFE OU VEDANTE ANAERÓBICO PARA ROSCA); APERTO SEM DEFORMAR AS CONEXÕES.',
        '3. INSPEÇÃO VISUAL DE 100% DAS JUNTAS (ASME B31.3, 341.4): ROSCA SEM DANOS E COM FIOS APARENTES APÓS O APERTO'
        + ('; GALVANIZAÇÃO RECOMPOSTA (TINTA RICA EM ZINCO) NOS FIOS EXPOSTOS.' if galv else '.'),
        '4. ESTANQUEIDADE DE TODAS AS JUNTAS VERIFICADA NO TESTE DE PRESSÃO (ASME B31.3, 345).'
        + (' NÃO SOLDAR TUBOS OU CONEXÕES GALVANIZADOS.' if galv else '')] if roscado else [
        'NOTAS',
        '1. TIPOS E QUANTIDADES POR LINHA A PARTIR DO MODELO 3D. SOLDAS DE CAMPO = MARCAS "SC" DOS ISOMÉTRICOS (INCLUI AS EMENDAS DE BARRA DE 6 m DEFINIDAS',
        ('    PELO ISOGEN). NUMERAÇÃO DAS SOLDAS DE OFICINA: LISTA DE SOLDAS DE CADA DESENHO DE SPOOL' + (f' (E NOS ISOMÉTRICOS A1 DA LINHA {", ".join(cfg()["linhasA1"])}).' if cfg()['linhasA1'] else '.') if a.spools else
         ('    PELO ISOGEN). SOLDAS NUMERADAS NOS ISOMÉTRICOS A1 DA LINHA ' + ', '.join(cfg()['linhasA1']) if cfg()['linhasA1'] else '    PELO ISOGEN). SOLDAS NUMERADAS PELO FABRICANTE') + '; MAPA DE SOLDAS (REGISTRO POR SOLDA) PELO FABRICANTE.'),
        '2. SOLDAGEM CONFORME ASME B31.3 E ASME IX: PROCEDIMENTOS (EPS/RQP) E SOLDADORES QUALIFICADOS.',
        '3. EXAME VISUAL CONFORME ASME B31.3, 341.4. EM SERVIÇO DE FLUIDO NORMAL: RADIOGRAFIA OU ULTRASSOM EM NO MÍNIMO 5% DAS SOLDAS',
        f'    CIRCUNFERENCIAIS DE TOPO, ESCOLHIDAS AO ACASO PELO INSPETOR (341.4.1); NESTE SISTEMA: {topo} SOLDAS DE TOPO -> MÍNIMO {math.ceil(topo * 0.05)} EXAMINADAS.',
        '    EM CATEGORIA D: SOMENTE EXAME VISUAL (341.4.2). CATEGORIA A CONFIRMAR COM AS CONDIÇÕES DE PROJETO.',
        '4. SOLDAS DE CAMPO: PREVER SOBRA DE AJUSTE NO TUBO CONFORME PRÁTICA DO MONTADOR.',
        '5. JUNTAS ROSCADAS BSP (VÁLVULA E ENGATE): VEDANTE ADEQUADO À ÁGUA; NÃO SÃO SOLDAS.'])
    d.salvar(os.path.join(a.saida, f'{num}_{rev}.pdf'))
    gravar_csv(os.path.join(a.saida, f'{num}_{rev}.csv'), [c[0].replace('\n', ' ') for c in cols], ls)

    # ---------------- NG: notas gerais
    num = f'{a.prefixo}-NG-001'
    d = Doc(a, num, 'NOTAS GERAIS - FABRICAÇÃO, MONTAGEM, INSPEÇÃO E TESTE', paisagem=False)
    secoes = [
        ('1. ABRANGÊNCIA', [f'Tubulações de {a.servico.lower()} da área {area(nomes)} (linhas {faixa(nomes).replace(" A ", " a ")}), conforme os desenhos listados na lista de',
                            f'documentos (planta, cortes, isométricos e spools). Escopo de fornecimento e serviços: {a.prefixo}-ES-001.',
                            'Prevalece o documento de revisão mais recente.']),
        ('2. CÓDIGOS E NORMAS', ['Projeto, fabricação, montagem, inspeção e teste: ASME B31.3 (código de projeto a confirmar pelo cliente).',
                                 'Tubos: ASME B36.10M / ASTM A106 Gr. B. Conexões (curvas, tês, tês de redução e reduções), TODAS de',
                                 'solda de topo: ASME B16.9 / ASTM A234 WPB. Sem solda de encaixe (SW) e sem olets. Chanfros: ASME B16.25.',
                                 'Roscas: BSP (ISO 7-1). Qualificação de soldagem: ASME Seção IX.']),
        ('3. MATERIAIS', [f'Conforme especificação de tubulação {a.spec} e lista de materiais {a.prefixo}-LM-001.',
                          'Materiais com certificado de qualidade (rastreabilidade por corrida) e inspeção de recebimento.',
                          'Não substituir material sem aprovação da engenharia.']),
        ('4. FABRICAÇÃO', ['Cortes e comprimentos conforme lista de corte de cada isométrico; "CHANFRADO" = chanfro para solda de topo,',
                           '"CORTE RETO" = ponta lisa, "ROSCADO" = rosca BSP (só no tubo de 1" que rosqueia na válvula do ponto de uso).',
                           'Derivações: tê de redução de topo; de 3" para 1": tê 3"x2" + redução concêntrica 2"x1".',
                           'Peças fabricadas limpas internamente, sem respingos e escória; extremidades protegidas até a montagem.',
                           ('Fabricar os spools conforme os desenhos de spool (um desenho por spool: lista de materiais, de corte e de soldas).'
                            if a.spools else 'Desenho de spool só para conjunto soldado fora de padrão (ex.: manifold com saídas inclinadas ou de diâmetros'),
                           (f'Identificar cada spool com o número do desenho de spool (ex.: {sorted(nomes)[-1]}-SP01).'
                            if a.spools else '    diferentes). Neste sistema não há: derivações a 90° com tê padrão; fabricar pelos isométricos.')]),
        ('5. SOLDAGEM E INSPEÇÃO', ['Somente procedimentos (EPS/RQP) e soldadores qualificados conforme ASME IX.',
                                    'Exames conforme ASME B31.3, parágrafo 341, e lista de soldas ' + f'{a.prefixo}-LS-001.',
                                    'Registrar soldador, data e resultado de exame de cada solda (mapa de soldas).']),
        ('6. MONTAGEM', ['Coordenadas (L/O, N/S) e elevações (EL) em mm, na linha de centro, conforme planta e isométricos.',
                         'Soldas de campo indicadas "SC" nos isométricos; ajustar no campo antes de soldar.',
                         'Suportação conforme projeto de suportes (a emitir); não usar a tubulação como apoio provisório.',
                         'Válvulas instaladas com acionamento acessível, conforme indicado nos isométricos.']),
        ('7. TESTE DE PRESSÃO', ['Teste hidrostático conforme ASME B31.3, 345.4: pressão de teste = 1,5 x pressão de projeto (a definir).',
                                 'Água limpa; pressão mantida no mínimo 10 minutos e todas as juntas inspecionadas.',
                                 'Em Categoria D, a critério do cliente, teste de estanqueidade em serviço (345.7).',
                                 'Após o teste, drenar e lavar a rede (flushing) até água limpa nos pontos de uso.']),
        ('8. PINTURA E IDENTIFICAÇÃO', ['Pintura conforme especificação de pintura do cliente (a definir).',
                                        'Identificar as linhas com o número da linha, o serviço e o sentido de fluxo.']),
        ('9. DOCUMENTAÇÃO FINAL (DATA BOOK)', ['Certificados de materiais, EPS/RQP e qualificação de soldadores, mapa de soldas, relatórios de exames,',
                                               'relatório do teste de pressão e desenhos "como construído" (as built).']),
        ('10. PENDÊNCIAS DESTA REVISÃO', ['Pressão e temperatura de projeto; categoria de fluido; ligação ao bocal da bomba (flange ou rosca e classe);',
                                          'projeto de suportes; especificação de pintura.']),
    ]
    if roscado:
        # rede roscada: troca as seções de normas, fabricação, juntas, montagem, teste, data book e pendências
        pend = [p.strip() for p in cfg().get('pendencias', []) if p.strip()] or ['Pressão e temperatura de projeto; categoria de fluido;',
                                                                                  'projeto de suportes; especificação de pintura.']
        normas = (['Projeto, fabricação, montagem, inspeção e teste: ASME B31.3 (código de projeto a confirmar pelo cliente).',
                   'Tubos: aço carbono galvanizado, classe pesada, ABNT NBR 5580, com rosca BSP nas extremidades.',
                   'Conexões: ferro maleável galvanizado, ABNT NBR 6943 / ISO 49, rosca BSP. Roscas: ABNT NBR NM ISO 7-1 (BSP).',
                   'Válvulas: esfera tripartida, extremidades roscadas BSP (ASME B16.34). Sistema sem soldas e sem flanges.']
                  if galv else
                  ['Projeto, fabricação, montagem, inspeção e teste: ASME B31.3 (código de projeto a confirmar pelo cliente).',
                   f'Tubos, conexões e válvulas roscados conforme especificação {a.spec}. Roscas: BSP (ISO 7-1). Sistema sem soldas.'])
        fab = ['Cortes e comprimentos conforme a lista de corte de cada isométrico ("ROSCADO" = rosca BSP cônica na extremidade).',
               'O comprimento de corte já inclui o trecho rosqueado dentro das conexões (medido até o fundo da rosca).',
               'Tubo de 6000 mm na lista de corte = barra inteira. Roscas abertas sem rebarbas, com tarraxa ou máquina adequada.',
               *(['Recompor a galvanização (tinta rica em zinco) nos fios expostos e nos danos.'] if galv else []),
               'Peças limpas internamente; extremidades protegidas até a montagem. Sem desenhos de spool: montagem peça a peça pelos isométricos.']
        tst = ['Teste conforme ASME B31.3: hidrostático (345.4, 1,5 x pressão de projeto) ou pneumático (345.5, 1,1 x pressão de',
               'projeto), conforme procedimento aprovado pelo cliente. Pressão mantida no mínimo 10 minutos; todas as juntas inspecionadas',
               '(solução de espuma no teste pneumático). Teste pneumático: dispositivo de alívio e área isolada (345.5).',
               f'Após o teste, soprar a rede com {"ar seco e limpo" if "AR" in fluido.upper() else "o próprio fluido"} até sair limpa nos pontos de uso'
               + ('; se o teste for hidrostático, drenar e secar antes.' if 'AR' in fluido.upper() else '.')]
        troca = {
            '2. CÓDIGOS E NORMAS': normas,
            '4. FABRICAÇÃO': fab,
            '5. SOLDAGEM E INSPEÇÃO': ('5. JUNTAS ROSCADAS E INSPEÇÃO', [
                f'Vedante de rosca compatível com {fluido.lower()} (fita PTFE ou vedante anaeróbico para rosca); aperto sem deformar as conexões.',
                f'Inspeção visual de 100% das juntas e estanqueidade no teste de pressão (lista de juntas {a.prefixo}-LS-001).',
                *(['Não soldar tubos ou conexões galvanizados.'] if galv else [])]),
            '6. MONTAGEM': ['Coordenadas (L/O, N/S) e elevações (EL) em mm, na linha de centro, conforme planta e isométricos.',
                            'Uniões nas posições dos isométricos (montagem e desmontagem); não deslocar sem consulta à engenharia.',
                            'Suportação conforme projeto de suportes (a emitir); não usar a tubulação como apoio provisório.',
                            'Válvulas instaladas com acionamento acessível, conforme indicado nos isométricos.'],
            '7. TESTE DE PRESSÃO': tst,
            '9. DOCUMENTAÇÃO FINAL (DATA BOOK)': ['Certificados de materiais, registro de inspeção das juntas, relatório do teste de pressão e',
                                                  'desenhos "como construído" (as built).'],
            '10. PENDÊNCIAS DESTA REVISÃO': pend,
        }
        novas = []
        for tit, ps in secoes:
            t2 = troca.get(tit)
            novas.append(t2 if isinstance(t2, tuple) else (tit, t2 if t2 is not None else ps))
        secoes = novas
    ax = d.nova()
    y = d.H - 47
    for tit, ps in secoes:
        if y < 30 + 4.2 * (len(ps) + 1):
            ax = d.nova()
            y = d.H - 47
        ax.text(14, y, tit, fontsize=8.5, fontweight='bold', va='center')
        y -= 5.2
        for p in ps:
            ax.text(17, y, p, fontsize=7.3, va='center')
            y -= 4.3
        y -= 2.5
    d.salvar(os.path.join(a.saida, f'{num}_{rev}.pdf'))

    # ---------------- ES: escopo de fornecimento e serviços
    spools = {k: int(v) for k, v in (x.split('=') for x in a.spools.split(',') if '=' in x)}
    des = dict(x.split('=', 1) for x in a.desenhos.split(';') if '=' in x)
    por_dn = collections.Counter()
    for n in nomes:
        for c in linhas[n]:
            if c['tipo'] == 'PIPE' and not c['cont'] and len(c['ep']) >= 2:
                por_dn[c['ep'][0][3]] += math.dist(c['ep'][0][:3], c['ep'][1][:3]) / 1000
    n_campo = sum(campo.values()) if campo else 0
    roscadas = sum(v for k, v in tot.items() if k[0].startswith('JUNTA'))
    n_valv = sum(1 for n in nomes for c in linhas[n] if c['tipo'] == 'VALVE' and not c['cont'])
    num = f'{a.prefixo}-ES-001'
    d = Doc(a, num, 'ESCOPO DE FORNECIMENTO E SERVIÇOS - TUBULAÇÃO', paisagem=False)
    q = [f'Tubo aço carbono ASTM A106 Gr.B SCH 40: ' + '; '.join(f'{pol(k)} = {v:.1f} m' for k, v in sorted(por_dn.items(), reverse=True)) + f'; total {tot_m:.1f} m.',
         f'Peso nominal dos componentes (tubo vazio): {peso_tot:.0f} kg. Itens e quantidades por linha: {a.prefixo}-LM-001.',
         (f'Spools a fabricar: {sum(spools.values())} (um desenho de spool cada): ' + ', '.join(f'{k[-3:]} = {v}' for k, v in sorted(spools.items())) + '.'
          if spools else 'Spools (conjuntos soldados fora de padrão: manifold, saída inclinada, diâmetros diferentes): nenhum neste sistema.'),
         f'Soldas: {soldas} ({topo} de topo)' + (f'; {n_campo} de campo e {soldas - n_campo} de oficina' if campo else '') + f'. Juntas roscadas BSP: {roscadas}.',
         (f'Pontos de uso: {tot_pu} (válvula esfera na ponta livre da descida). Válvulas: {n_valv}.' if roscado else
          f'Pontos de uso: {tot_pu} (válvula esfera 1" + engate rápido camlock 1" tipo F rosqueado direto na válvula). Válvulas: {n_valv}.')]
    falta_sp = [n for n in nomes if spools and n not in spools]
    if falta_sp:
        q.insert(3, 'Desenhos de spool a emitir: ' + ', '.join(falta_sp) + ' (até lá, fabricar pelo isométrico da linha).')
    secoes = [
        ('1. OBJETO', [f'Fornecimento de materiais, fabricação, montagem, inspeção e teste das tubulações de {a.servico.lower()} da área {area(nomes)},',
                       f'linhas {faixa(nomes).replace(" A ", " a ")} (projeto ' + (a.projeto or '') + ').']),
        ('2. DOCUMENTOS DE REFERÊNCIA', [f'Lista de documentos {a.prefixo}-LD-001 e todos os documentos nela listados, na revisão indicada:',
                                         'planta ' + des.get('PL', f'{a.prefixo}-PL-001') + ', cortes ' + des.get('CE', f'{a.prefixo}-CE-001') + ', isométrico geral ' + des.get('IG', f'{a.prefixo}-IG-001') + ',',
                                         f'isométricos {faixa(nomes).replace(" A ", " a ")}' + (', desenhos de spool' if spools else '') + ', listas de linhas, materiais e soldas, notas gerais.']),
        ('3. QUANTIDADES (DO MODELO 3D, SEM SOBRA)', q),
        ('4. FORNECIMENTO DE MATERIAIS', ['Conforme lista de materiais e especificação ' + a.spec + ', com certificados de qualidade (rastreáveis).',
                                          'Responsável pela compra (contratada ou cliente) e percentual de sobra: A DEFINIR PELO CLIENTE.',
                                          'Consumíveis de soldagem, vedantes de rosca e materiais de teste: pela contratada.']),
        ('5. SERVIÇOS INCLUÍDOS', [('Fabricação dos spools em oficina conforme os desenhos de spool' if spools else 'Fabricação das peças em oficina conforme os isométricos') + ' (corte, chanfro, ajuste e soldagem).',
                                   'Transporte, montagem e soldas de campo conforme planta, cortes e isométricos.',
                                   'Instalação dos pontos de uso (válvula e engate) e das válvulas.',
                                   'Ensaios e exames conforme ' + f'{a.prefixo}-LS-001 e ASME B31.3 (visual; RT/UT por amostragem quando aplicável).',
                                   'Teste hidrostático, drenagem e limpeza (flushing) da rede; identificação das linhas.',
                                   'Data book (certificados, EPS/RQP, soldadores, mapa de soldas, relatórios) e desenhos como construído.']),
        ('6. NÃO INCLUÍDO / PENDENTE NESTA REVISÃO', ['Suportes de tubulação: projeto a emitir (fornecimento e montagem a confirmar).',
                                                      'Pintura: especificação do cliente a definir.',
                                                      'Ligação ao bocal da bomba (tipo e classe a definir). Isolamento térmico: não previsto.',
                                                      'Pressão e temperatura de projeto, categoria de fluido e pressão de teste: a definir.',
                                                      'Obras civis, estruturas metálicas e equipamentos: fora deste escopo.']),
        ('7. CRITÉRIOS DE ACEITAÇÃO', ['ASME B31.3: exame visual de 100% das soldas; RT/UT conforme categoria de fluido; teste conforme 345.',
                                       'Dimensões conforme isométricos (coordenadas e elevações na linha de centro, em mm).']),
    ]
    ax = d.nova()
    y = d.H - 47
    for tit, ps in secoes:
        if y < 30 + 4.2 * (len(ps) + 1):
            ax = d.nova()
            y = d.H - 47
        ax.text(14, y, tit, fontsize=8.5, fontweight='bold', va='center')
        y -= 5.2
        for p in ps:
            ax.text(17, y, p, fontsize=7.3, va='center')
            y -= 4.3
        y -= 2.5
    d.salvar(os.path.join(a.saida, f'{num}_{rev}.pdf'))
    # números da emissão para o ESCOPO no padrão BIM Engineering Suite (Automação\ESCOPO): o emissao.ps1 troca os marcadores
    # {{chave}} do JSON "escopoPadrao" do projeto por estes valores (regra do usuário 06/11/2026)
    br = lambda v, n=1: f'{v:,.{n}f}'.replace(',', 'X').replace('.', ',').replace('X', '.')
    od = {0.5: 21.3, 0.75: 26.7, 1.0: 33.4, 1.25: 42.2, 1.5: 48.3, 2.0: 60.3, 2.5: 73.0, 3.0: 88.9, 4.0: 114.3, 6.0: 168.3}
    area_m2 = sum(math.pi * od.get(k, 0) / 1000 * v for k, v in por_dn.items()) * 1.05   # +5% conexões
    valores = {'rev': a.rev, 'data': a.data, 'linhas': faixa(nomes).replace(' A ', ' a '), 'n_linhas': str(len(nomes)),
               'tubo_total': br(tot_m), 'tubo_por_dn': '; '.join(f'{pol(k)} = {br(v)} m' for k, v in sorted(por_dn.items(), reverse=True)),
               'peso': br(peso_tot, 0), 'soldas': str(soldas), 'soldas_topo': str(topo), 'soldas_campo': str(n_campo),
               'soldas_oficina': str(soldas - n_campo), 'roscadas': str(roscadas), 'pontos_uso': str(tot_pu), 'valvulas': str(n_valv),
               'area_pintura': br(area_m2, 0), 'spec': a.spec, 'prefixo': a.prefixo}
    with open(os.path.join(a.saida, 'escopo_valores.json'), 'w', encoding='utf-8') as fj:
        json.dump(valores, fj, ensure_ascii=False, indent=1)
    print('listas:', ', '.join(f'{a.prefixo}-{t}-001' for t in ('LL', 'LM', 'LS', 'NG', 'ES')),
          f'| tubo total {tot_m:.1f} m, {tot_pu} pontos de uso, {soldas} soldas ({topo} de topo), {peso_tot:.0f} kg')


if __name__ == '__main__':
    main()
