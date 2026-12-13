# -*- coding: utf-8 -*-
"""
Revit (rede lida em JSON) -> PCF por linha, para tubulação ROSCADA BSP (spec PAG-GALV-BSP, conexões TUPY).
Usado no ar comprimido de serviço PRJ0001. Irmão do revit_para_pcf.py (solda de topo, água PRJ0001).

O que faz:
  - lê as medidas das portas (fundo da rosca) da PRÓPRIA spec (.pspc), pelo ItemCode: o PCF e a spec não divergem;
  - mantém os centros das conexões do Revit (cotovelo, tê, união, válvula) e recalcula as pontas:
      porta = centro + direção x (distância centro-porta da spec);
    os tubos vão de porta a porta (com isso o tubo entra a rosca inteira no tê TUPY, cujo conector no Revit fica na
    face da peça; no cotovelo, na união e na bucha o conector do Revit já fica no fundo da rosca);
  - bucha de redução: rosca macho na porta da conexão hospedeira, porta fêmea calculada pela spec;
  - divide em linhas: linha principal a partir da alimentação (ponta livre de 1 1/2") e uma linha nova em cada
    derivação de 1 1/2" de um tê de 1 1/2"; derivações de 3/4" ficam na linha de onde saem; ramal de 1 1/2" com
    menos de 10 m de tubo e sem derivação de 1 1/2" volta para a linha mãe;
  - relatório: tubos acima da barra de 6 m depois da correção, pontas livres, maiores mudanças de comprimento.

Uso:  python -I revit_para_pcf_roscado.py <rede_revit.json> <pasta_saida> [prefixo_linha] [spec.pspc]
      (mesma chamada do botão "Tubulação p/ Plant 3D" do RVT RM; spec padrão = specs/PAG-GALV-BSP.pspc ao lado do script;
       área = primeiro bloco do prefixo, ex. 700-ARS -> 700; registros sem "id" (origem) são ignorados)
"""
import collections
import json
import math
import os
import re
import sqlite3
import sys

BARRA = 6000.0


def sub(a, b): return tuple(x - y for x, y in zip(a, b))
def add(a, b): return tuple(x + y for x, y in zip(a, b))
def mul(a, s): return tuple(x * s for x in a)
def dot(a, b): return sum(x * y for x, y in zip(a, b))
def norm(a): return math.sqrt(dot(a, a))
def unit(a):
    n = norm(a)
    return mul(a, 1 / n) if n else a
def dist(a, b): return norm(sub(a, b))


POL = {15: 0.5, 20: 0.75, 25: 1.0, 32: 1.25, 40: 1.5, 50: 2.0, 65: 2.5, 80: 3.0, 100: 4.0}


def pol_de_tam(tam):
    """'40 mm-20 mm' (ou com caractere estragado) -> [1.5, 0.75]"""
    return [POL[int(x)] for x in re.findall(r'(\d+)', tam or '')]


def code_nd(nd):
    return f'{nd:g}'.replace('.', 'P')


# ------------------------------------------------------------------------- spec
class SpecInfo:
    def __init__(self, pspc):
        uri = 'file:/' + os.path.abspath(pspc).replace(os.sep, '/').replace(' ', '%20') + '?mode=ro'
        c = sqlite3.connect(uri, uri=True)
        self.nome = c.execute("select Name from RepositoryDescriptor").fetchone()[0]
        self.itens = {}
        for ic, geo, iso in c.execute("select ItemCode, ContentGeometryParamDefinition, ContentIsoSymbolDefinition from EngineeringItems"):
            p = dict((k, float(v)) for k, v in re.findall(r'([A-Z0-9]+)=(-?[0-9.]+)', geo or ''))
            iso_d = dict(re.findall(r'([A-Z]+)=([A-Z0-9\-]+)', iso or ''))
            self.itens[ic] = (p, iso_d)
        self.prefixo = re.match(r'([A-Z]+-[A-Z]+)-', next(iter(self.itens))).group(1)

    def code(self, curto, d1, d2=None):
        c = f'{self.prefixo}-{curto}-{code_nd(d1)}' + (f'X{code_nd(d2)}' if d2 and d2 != d1 else '')
        if c not in self.itens:
            raise KeyError(f'peça {c} não existe na spec {self.nome}')
        return c

    def g(self, code):
        return self.itens[code][0]

    def iso(self, code):
        return self.itens[code][1]

    # distâncias centro-porta em mm (convenção do catálogo ASME do Plant; ver gerar_spec_galv.py)
    def porta_cotovelo(self, code):
        p = self.g(code)
        return (p['L1'] - p['I1']) * 25.4

    def porta_te(self, code):
        p = self.g(code)
        return p['L1'] * 25.4, p['L3'] * 25.4

    def meia_uniao(self, code):
        p = self.g(code)
        return ((p['L1'] + p['L2'] + p['L3']) / 2 - p['I1']) * 25.4

    def meia_valvula(self, code):
        return self.g(code)['L'] * 25.4 / 2

    def bucha(self, code):
        """distância da porta macho (ponta da rosca) à porta fêmea"""
        p = self.g(code)
        return (p['L1'] + p['L2'] - p['I2']) * 25.4


# ------------------------------------------------------------------------- rede
class Con:
    def __init__(self, c):
        self.i = c['i']
        self.p = tuple(c['p'])
        self.d = unit(tuple(c['d']))
        self.lig = [x for x in c['lig']]


class Elem:
    def __init__(self, e):
        self.id = e['id']
        self.cat = e['cat']
        self.part = e.get('part')
        self.tam = e.get('tam')
        self.marca = e.get('marca')
        self.cons = [Con(c) for c in e['con']]
        self.nds = pol_de_tam(self.tam)
        if self.cat == 'PipeCurves':
            self.tipo = 'TUBO'
        elif self.cat == 'PipeAccessory':
            self.tipo = 'VALV'
        else:
            self.tipo = {'Elbow': 'COTOVELO', 'Tee': 'TE', 'Union': 'UNIAO', 'Transition': 'BUCHA'}.get(self.part, self.part)

    def con_para(self, outro_id):
        return [c for c in self.cons if outro_id in c.lig]

    def centro(self):
        if self.tipo in ('COTOVELO', 'TE'):
            # interseção dos eixos de duas portas não paralelas
            a = self.cons[0]
            b = next(c for c in self.cons[1:] if abs(dot(a.d, c.d)) < 0.99)
            w = sub(a.p, b.p)
            A, B, C = dot(a.d, a.d), dot(a.d, b.d), dot(b.d, b.d)
            D, E_ = dot(a.d, w), dot(b.d, w)
            den = A * C - B * B
            t = (B * E_ - C * D) / den
            return add(a.p, mul(a.d, t))
        return mul(add(self.cons[0].p, self.cons[1].p), 0.5)


SPEC_PADRAO = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'specs', 'PAG-GALV-BSP.pspc')


def main(arq, saida, prefixo='700-ARS', pspc=SPEC_PADRAO):
    area = prefixo.split('-')[0]
    os.makedirs(saida, exist_ok=True)
    spec = SpecInfo(pspc)
    dados = json.load(open(arq, encoding='utf-8'))
    cab = next((d for d in dados if 'id' not in d), {})
    # ordem estável: o Revit devolve elementos/conectores/ligações em ordem que muda de uma sessão para outra,
    # e a numeração das linhas sairia diferente para o mesmo modelo (achado da sessão da água, 05/11/2026)
    elems = sorted((e for e in dados if 'id' in e), key=lambda e: e['id'])
    for e in elems:
        e['con'] = sorted(e['con'], key=lambda c: c['i'])
        for c in e['con']:
            c['lig'] = sorted(c['lig'])
    E = {e['id']: Elem(e) for e in elems}
    rel = [f'Origem: {cab.get("arquivo", arq)} (alterado sem salvar: {cab.get("modificado")})',
           f'Spec: {spec.nome} ({len(spec.itens)} peças)', '']

    # ---------------- portas novas (Plant) de cada conexão/acessório
    porta = {}        # (eid, con.i) -> ponto
    item = {}         # eid -> item code
    centro = {}
    for e in E.values():
        if e.tipo == 'TUBO':
            continue
        nd = e.nds[0]
        if e.tipo == 'COTOVELO':
            item[e.id] = spec.code('COTOVELO-90', nd)
            c = e.centro()
            for k in e.cons:
                porta[(e.id, k.i)] = add(c, mul(k.d, spec.porta_cotovelo(item[e.id])))
        elif e.tipo == 'TE':
            item[e.id] = spec.code('TE-90', nd)
            c = e.centro()
            run, br = spec.porta_te(item[e.id])
            for k in e.cons:
                outro = [x for x in e.cons if x is not k]
                eh_ramal = all(abs(dot(k.d, x.d)) < 0.5 for x in outro)
                porta[(e.id, k.i)] = add(c, mul(k.d, br if eh_ramal else run))
        elif e.tipo == 'UNIAO':
            item[e.id] = spec.code('UNIAO', nd)
            c = e.centro()
            for k in e.cons:
                porta[(e.id, k.i)] = add(c, mul(k.d, spec.meia_uniao(item[e.id])))
        elif e.tipo == 'VALV':
            item[e.id] = spec.code('VALV-ESFERA-TRIP', nd)
            c = e.centro()
            for k in e.cons:
                porta[(e.id, k.i)] = add(c, mul(k.d, spec.meia_valvula(item[e.id])))
        elif e.tipo == 'BUCHA':
            continue
        else:
            raise SystemExit(f'peça não tratada: {e.id} {e.cat} {e.part}')
        centro[e.id] = c
    # buchas: porta macho (maior DN) = porta da conexão hospedeira; fêmea = macho + direção x medida da spec
    for e in E.values():
        if e.tipo != 'BUCHA':
            continue
        d1, d2 = max(e.nds), min(e.nds)
        item[e.id] = spec.code('BUCHA-RED', d1, d2)
        grande = min(e.cons, key=lambda k: -k.d[0] * 0)  # placeholder, escolhido abaixo
        cs = sorted(e.cons, key=lambda k: -k.dn if hasattr(k, 'dn') else 0)
        # conector grande = o que liga numa conexão (tê/cotovelo); pequeno = o que liga no tubo de 3/4"
        host = None
        for k in e.cons:
            for o in k.lig:
                if o in E and E[o].tipo in ('TE', 'COTOVELO'):
                    host, grande = (o, E[o].con_para(e.id)[0]), k
        if host is None:
            raise SystemExit(f'bucha {e.id} sem tê/cotovelo hospedeiro')
        pequeno = next(k for k in e.cons if k is not grande)
        pm = porta[(host[0], host[1].i)]
        # direção = a perna da conexão hospedeira (centro -> porta); a dos conectores da bucha no Revit (7,5 mm entre si,
        # arredondados a 0,1 mm) dava até ~1 grau de erro
        dirn = unit(sub(pm, centro[host[0]]))
        porta[(e.id, grande.i)] = pm
        porta[(e.id, pequeno.i)] = add(pm, mul(dirn, spec.bucha(item[e.id])))

    adj = collections.defaultdict(list)
    for e in E.values():
        for k in e.cons:
            for o in k.lig:
                if o in E:
                    adj[e.id].append((o, k))

    # ---------------- retificação: cada trecho reto exatamente no eixo da perna da peça de onde sai
    # (as coordenadas do Revit vêm arredondadas a 0,1 mm; em tubo curto isso vira 0,1-0,2 grau e o Plant recusa ligar
    #  "unparallel ports" — ensaio PRJ0001 06/11/2026). Percorre a rede a partir da alimentação; cada peça nova é só
    # TRANSLADADA (sem girar) para a sua porta cair na reta da perna anterior, mantendo a distância ao longo do eixo.
    for e in E.values():
        if e.tipo == 'BUCHA' and e.id not in centro:
            centro[e.id] = mul(add(porta[(e.id, e.cons[0].i)], porta[(e.id, e.cons[1].i)]), 0.5)

    def mover_peca(eid, v):
        centro[eid] = add(centro[eid], v)
        for k in E[eid].cons:
            porta[(eid, k.i)] = add(porta[(eid, k.i)], v)

    def perna(eid, ki):
        e = E[eid]
        if e.tipo == 'BUCHA':
            outra = next(k for k in e.cons if k.i != ki)
            return unit(sub(porta[(eid, ki)], porta[(eid, outra.i)]))
        return unit(sub(porta[(eid, ki)], centro[eid]))

    sem_pipe = [x.id for x in E.values() if x.tipo != 'TUBO']
    soltas0 = [x.id for x in E.values() if x.tipo != 'VALV' and x.tipo != 'TUBO' and max(x.nds) >= 1.5
               and any(not [o for o in k.lig if o in E] for k in x.cons)]
    raiz0 = soltas0[0] if soltas0 else sem_pipe[0]
    fixo, fila, maior_mov = {raiz0}, [raiz0], 0.0
    while fila:
        x = fila.pop(0)
        for k in E[x].cons:
            p0, u = porta[(x, k.i)], perna(x, k.i)
            for o in [o for o in k.lig if o in E]:
                alvo, ko = None, None
                if E[o].tipo == 'TUBO':
                    t = E[o]
                    kt = next(c for c in t.cons if x in c.lig)
                    outra = next(c for c in t.cons if c is not kt)
                    viz = [v for v in outra.lig if v in E and v != o]
                    if not viz:
                        continue
                    alvo = viz[0]
                    ko = min(E[alvo].con_para(o), key=lambda c: dist(c.p, outra.p))
                    pa = porta[(alvo, ko.i)]
                    ao_longo = dot(sub(pa, p0), u)
                    nova = add(p0, mul(u, ao_longo))
                else:
                    alvo = o
                    ko = min(E[alvo].con_para(x), key=lambda c: dist(c.p, k.p))
                    pa = porta[(alvo, ko.i)]
                    nova = p0
                if alvo in fixo:
                    continue
                v = sub(nova, pa)
                maior_mov = max(maior_mov, norm(v))
                if E[alvo].tipo in ('VALV', 'UNIAO') and len(E[alvo].cons) == 2:
                    # peça em linha: também GIRA para o eixo do trecho (válvulas do Revit vêm até 0,13 grau tortas)
                    ko2 = next(c for c in E[alvo].cons if c is not ko)
                    vao = dist(porta[(alvo, ko.i)], porta[(alvo, ko2.i)])
                    sentido = u if E[o].tipo == 'TUBO' else mul(u, 1)
                    porta[(alvo, ko.i)] = nova
                    porta[(alvo, ko2.i)] = add(nova, mul(sentido, vao))
                    centro[alvo] = add(nova, mul(sentido, vao / 2))
                else:
                    mover_peca(alvo, v)
                fixo.add(alvo)
                fila.append(alvo)
    rel.append(f'Retificação dos trechos: {len(fixo)} de {len(sem_pipe)} peças alinhadas a partir de {raiz0}; '
               f'maior deslocamento lateral {maior_mov:.2f} mm')
    if maior_mov > 3.0:
        rel.append('ATENÇÃO: deslocamento lateral acima de 3 mm — conferir a modelagem no Revit (peça fora do eixo)')

    # ---------------- tubos de porta a porta (com ajuste de união para caber na barra de 6 m)
    def montar_tubos():
        tubos, livres = {}, []
        for e in E.values():
            if e.tipo != 'TUBO':
                continue
            nd = e.nds[0]
            pts, viz_de = [], []
            for k in e.cons:
                viz = [o for o in k.lig if o in E]
                if not viz:
                    pts.append(k.p)
                    livres.append((e.id, k.p))
                    viz_de.append(None)
                    continue
                o = viz[0]
                ko = min(E[o].con_para(e.id), key=lambda x: dist(x.p, k.p))
                pts.append(porta[(o, ko.i)])
                viz_de.append(o)
            a, b = pts
            tubos[e.id] = dict(a=a, b=b, nd=nd, L=dist(a, b), L_rev=dist(e.cons[0].p, e.cons[1].p), viz=viz_de)
        return tubos, livres

    desloc_uniao = collections.defaultdict(lambda: (0.0, 0.0, 0.0))

    def mover_uniao(u, vetor):
        desloc_uniao[u] = add(desloc_uniao[u], vetor)
        centro[u] = add(centro[u], vetor)
        for k in E[u].cons:
            porta[(u, k.i)] = add(porta[(u, k.i)], vetor)

    def cadeia(tubos, tubo, uniao):
        """Empurra a união para longe do tubo; o excesso passa de união em união até um tubo com folga.
        Devolve a lista [(união, tubo que cresce)] ou None se nenhum tubo da cadeia tiver folga."""
        excesso = tubos[tubo]['L'] - BARRA
        passos, atual, u = [], tubo, uniao
        for _ in range(50):
            outro = next((o for o, k in adj[u] if o != atual and E[o].tipo == 'TUBO'), None)
            if outro is None:
                return None
            passos.append((u, outro))
            if tubos[outro]['L'] + excesso <= BARRA + 0.05:
                return passos, excesso
            excesso = tubos[outro]['L'] + excesso - BARRA
            prox = [o for o in tubos[outro]['viz'] if o is not None and o != u and E[o].tipo == 'UNIAO']
            if not prox:
                return None
            atual, u = outro, prox[0]
        return None

    ajustes = []
    for _ in range(3):
        tubos, livres = montar_tubos()
        longos = [eid for eid, tb in tubos.items() if tb['L'] > BARRA + 0.05]
        if not longos:
            break
        for eid in longos:
            tb = tubos[eid]
            if tb['L'] <= BARRA + 0.05:
                continue
            opcoes = [cadeia(tubos, eid, o) for o in tb['viz'] if o is not None and E[o].tipo == 'UNIAO']
            opcoes = [x for x in opcoes if x]
            if not opcoes:
                ajustes.append(f'ATENÇÃO tubo {eid} com {tb["L"]:.1f} mm: nenhuma união com folga para ajustar')
                continue
            passos, _ = min(opcoes, key=lambda x: len(x[0]))
            delta = tb['L'] - BARRA
            ant = eid
            for u, cresce in passos:
                # alvo = ponta distante do tubo que cresce; a união anda no sentido oposto
                pu = centro[u]
                alvo = tubos[cresce]['b'] if dist(tubos[cresce]['a'], pu) < dist(tubos[cresce]['b'], pu) else tubos[cresce]['a']
                vetor = mul(unit(sub(pu, alvo)), delta)   # entra no tubo longo (ele encurta, o outro cresce)
                mover_uniao(u, vetor)
                L_c = tubos[cresce]['L'] + delta
                ajustes.append(f'união {u} deslocada {delta:.1f} mm (tubo {ant} -> {BARRA:.0f} mm; tubo {cresce} -> {min(L_c, BARRA):.1f} mm)')
                delta = max(0.0, L_c - BARRA)
                ant = cresce
            tubos, livres = montar_tubos()
    rel += ['Ajustes de união (barra de 6 m):'] + [f'  {a}' for a in ajustes] + ['']
    mudanca = []
    for eid, tb in tubos.items():
        e = E[eid]
        eixo = unit(sub(e.cons[1].p, e.cons[0].p))
        v = sub(tb['b'], tb['a'])
        desvio = norm(sub(v, mul(eixo, dot(v, eixo))))
        if desvio > 1.0:
            rel.append(f'ATENÇÃO tubo {eid}: pontas novas saem do eixo do Revit em {desvio:.1f} mm')
        mudanca.append((tb['L'] - tb['L_rev'], eid))

    # ---------------- linhas (DFS a partir da alimentação)
    soltas_15 = [e.id for e in E.values() if e.tipo != 'VALV' and max(e.nds) >= 1.5 and any(not [o for o in k.lig if o in E] for k in e.cons)]
    raiz = soltas_15[0] if soltas_15 else next(iter(E))
    rel.append(f'Início da linha (alimentação): elemento {raiz} {E[raiz].tipo} {E[raiz].tam}')
    linha_de = {}
    linhas = collections.OrderedDict()
    pai = {}

    def nova(p=None):
        n = f'{prefixo}-{len(linhas) + 1:03d}'
        linhas[n] = []
        pai[n] = p
        return n

    L0 = nova()
    pilha = [(raiz, L0)]
    while pilha:
        eid, ln = pilha.pop()
        if eid in linha_de:
            continue
        linha_de[eid] = ln
        linhas[ln].append(eid)
        e = E[eid]
        for o, k in adj[eid]:
            if o in linha_de:
                continue
            nl = ln
            if e.tipo == 'TE' and E[o].tipo == 'TUBO' and E[o].nds[0] >= 1.5:
                outro = [x for x in e.cons if x is not k]
                if all(abs(dot(k.d, x.d)) < 0.5 for x in outro):
                    nl = nova(ln)
            pilha.append((o, nl))
    # ramal curto de 1 1/2" volta para a linha mãe
    comp_tubo = lambda ln: sum(tubos[i]['L'] for i in linhas[ln] if i in tubos)
    for ln in reversed(list(linhas)):
        if pai[ln] and comp_tubo(ln) < 10000 and ln not in pai.values():
            rel.append(f'{ln} ({comp_tubo(ln)/1000:.1f} m) é curta: volta para {pai[ln]}')
            for i in linhas[ln]:
                linha_de[i] = pai[ln]
            linhas[pai[ln]] += linhas.pop(ln)
    nomes = {ln: f'{prefixo}-{n + 1:03d}' for n, ln in enumerate(linhas)}
    linhas = collections.OrderedDict((nomes[ln], v) for ln, v in linhas.items())

    # ---------------- PCF
    I = '    '

    def fmt(p, bore=None, pt=None):
        s = f'{p[0]:18.6f}{p[1]:18.6f}{p[2]:18.6f}'
        if bore is not None:
            s += f'{bore:10.4f}'
        if pt:
            s += f'  {pt}'
        return s

    def pcf(eid):
        e = E[eid]
        sp = f'{I}PIPING-SPEC  {spec.nome}\n'
        if e.tipo == 'TUBO':
            t = tubos[eid]
            return (f'PIPE\n{I}END-POINT    {fmt(t["a"], t["nd"])}\n{I}END-POINT    {fmt(t["b"], t["nd"])}\n'
                    f'{I}ITEM-CODE  {spec.code("TUBO-GALV", t["nd"])}\n{sp}')
        code = item[eid]
        iso = spec.iso(code)
        tipo, skey = iso.get('TYPE', 'COUPLING'), iso.get('SKEY', 'COSC')
        nd = e.nds[0]
        if e.tipo == 'COTOVELO':
            a, b = (porta[(eid, k.i)] for k in e.cons)
            return (f'ELBOW\n{I}END-POINT    {fmt(a, nd, "SC")}\n{I}END-POINT    {fmt(b, nd, "SC")}\n'
                    f'{I}CENTRE-POINT {fmt(centro[eid])}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{I}ANGLE   9000\n{sp}')
        if e.tipo == 'TE':
            run = [k for k in e.cons if any(abs(dot(k.d, x.d)) > 0.9 for x in e.cons if x is not k)]
            br = next(k for k in e.cons if k not in run)
            return (f'TEE\n{I}END-POINT    {fmt(porta[(eid, run[0].i)], nd, "SC")}\n'
                    f'{I}END-POINT    {fmt(porta[(eid, run[1].i)], nd, "SC")}\n{I}CENTRE-POINT {fmt(centro[eid])}\n'
                    f'{I}BRANCH1-POINT {fmt(porta[(eid, br.i)], nd, "SC")}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')
        if e.tipo == 'BUCHA':
            d1, d2 = max(e.nds), min(e.nds)
            g_, p_ = sorted(e.cons, key=lambda k: dist(porta[(eid, k.i)], porta[(eid, e.cons[0].i)]))
            ks = sorted(e.cons, key=lambda k: 0 if any(o in E and E[o].tipo in ('TE', 'COTOVELO') for o in k.lig) else 1)
            return (f'{tipo}\n{I}END-POINT    {fmt(porta[(eid, ks[0].i)], d1, "SC")}\n'
                    f'{I}END-POINT    {fmt(porta[(eid, ks[1].i)], d2, "SC")}\n{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')
        a, b = (porta[(eid, k.i)] for k in e.cons)
        return (f'{tipo}\n{I}END-POINT    {fmt(a, nd, "SC")}\n{I}END-POINT    {fmt(b, nd, "SC")}\n'
                f'{I}SKEY  {skey}\n{I}ITEM-CODE  {code}\n{sp}')

    for ln, ids in linhas.items():
        with open(os.path.join(saida, f'{ln}.pcf'), 'w', encoding='utf-8', newline='\r\n') as f:
            f.write('ISOGEN-FILES  ISOCONFIG.FLS\nUNITS-BORE  INCH\nUNITS-CO-ORDS  MM\nUNITS-WEIGHT  KGS\n'
                    'UNITS-BOLT-DIA  INCH\nUNITS-BOLT-LENGTH  MM\n')
            f.write(f'PIPELINE-REFERENCE    {ln}\n{I}PIPING-SPEC  {spec.nome}\n{I}AREA  {area}\n')
            for eid in ids:
                f.write(pcf(eid))

    # ---------------- conferências e relatório
    # cada porta de ligação tem de coincidir com a porta do vizinho
    erros = 0
    pts = {}
    for eid, t in tubos.items():
        pts.setdefault(eid, []).extend([t['a'], t['b']])
    for (eid, i), p in porta.items():
        pts.setdefault(eid, []).append(p)
    for e in E.values():
        for k in e.cons:
            for o in k.lig:
                if o not in E or e.id > o:
                    continue
                if not any(dist(p, q) < 0.05 for p in pts[e.id] for q in pts[o]):
                    erros += 1
                    rel.append(f'ERRO ligação {e.id} x {o} não coincide')
    longos = sorted(((t['L'], eid) for eid, t in tubos.items() if t['L'] > BARRA + 0.5), reverse=True)
    curtos = sorted(((t['L'], eid) for eid, t in tubos.items() if t['L'] < 2 * 25.4), reverse=False)
    resumo = collections.Counter(item.values())
    rel += ['', f'LINHAS ({len(linhas)}):'] + [
        f'  {ln}: {len(ids)} peças, tubo {sum(tubos[i]["L"] for i in ids if i in tubos)/1000:.1f} m' for ln, ids in linhas.items()]
    rel += ['', f'Tubos: {len(tubos)} | soma Revit {sum(t["L_rev"] for t in tubos.values())/1000:.1f} m | '
                f'soma corrigida {sum(t["L"] for t in tubos.values())/1000:.1f} m']
    rel += [f'Tubos acima da barra de 6 m depois da correção (rosca dentro do tê): {len(longos)}'] + \
           [f'  tubo {eid}: {L:.1f} mm (Revit {tubos[eid]["L_rev"]:.1f})' for L, eid in longos]
    rel += [f'Tubos com menos de 2" (51 mm): {len(curtos)}'] + [f'  tubo {eid}: {L:.1f} mm' for L, eid in curtos]
    rel += [f'Pontas livres de tubo: {len(livres)}'] + [f'  tubo {eid} em {tuple(round(v, 1) for v in p)}' for eid, p in livres]
    rel += ['', 'Peças:'] + [f'  {n:4d}  {c}' for c, n in sorted(resumo.items())]
    rel += ['', f'Ligações que não coincidem: {erros}']
    open(os.path.join(saida, 'RELATORIO_CONVERSAO.txt'), 'w', encoding='utf-8').write('\n'.join(rel) + '\n')
    # deslocamentos das uniões (mm, coordenadas do Revit) e comprimento real de corte de cada tubo (porta a porta)
    json.dump({'unioes': {str(u): [round(v, 2) for v in d] for u, d in desloc_uniao.items() if norm(d) > 0.01},
               'tubos': {str(eid): dict(L=round(tb['L'], 1), L_revit=round(tb['L_rev'], 1), nd=tb['nd'], linha=linha_de.get(eid))
                         for eid, tb in tubos.items()}},
              open(os.path.join(saida, 'ajustes_revit.json'), 'w', encoding='utf-8'), indent=1)
    print('\n'.join(rel[-60:]))
    if erros:
        sys.exit(1)


if __name__ == '__main__':
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
