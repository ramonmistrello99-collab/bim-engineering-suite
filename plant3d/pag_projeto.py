# -*- coding: utf-8 -*-
"""
Dados do projeto para os geradores (planta, cortes, isométrico geral, listas): lidos do PAG_Projeto.json da pasta do
projeto Plant, cujo caminho o emissao.ps1 põe na variável de ambiente PAG_PROJETO_JSON. Sem o arquivo, valem os
padrões abaixo (os do PRJ0001, primeiro projeto feito com estas ferramentas).
Campos usados aqui: servico, fluido, area, prefixoDocumentos, origemSistema, linhasA1.
"""
import json
import os

PADRAO = {
    'servico': 'ÁGUA DE SERVIÇO',
    'fluido': 'ÁGUA',
    'area': '',
    'prefixoDocumentos': '',
    'origemSistema': 'BOCAL DA BOMBA (LIGAÇÃO A DEFINIR)',
    'linhasA1': [],
}
_cache = None


def cfg():
    global _cache
    if _cache is None:
        d = dict(PADRAO)
        p = os.environ.get('PAG_PROJETO_JSON', '')
        if p and os.path.exists(p):
            with open(p, encoding='utf-8-sig') as f:
                d.update({k: v for k, v in json.load(f).items() if v not in (None, '')})
        _cache = d
    return _cache


def principal(nomes):
    """Linha principal (tronco): a primeira em ordem (o conversor numera o tronco como -001)."""
    ns = sorted(nomes)
    return ns[0] if ns else ''


def faixa(nomes):
    """'700-AUG-001 A 008' (ou o nome único)."""
    ns = sorted(nomes)
    if not ns:
        return ''
    if len(ns) == 1:
        return ns[0]
    a, b = ns[0].rsplit('-', 1), ns[-1].rsplit('-', 1)
    return f'{ns[0]} A {b[1]}' if len(a) == 2 and len(b) == 2 and a[0] == b[0] else f'{ns[0]} A {ns[-1]}'


def curto(n):
    """Cabeçalho de coluna: '700-AUG-001' -> 'AUG\\n001'."""
    p = n.split('-')
    return '\n'.join(p[1:]) if len(p) >= 3 else n


def area(nomes):
    return cfg()['area'] or (sorted(nomes)[0].split('-')[0] if nomes else '')


def gravar_revisao(caminho, rev, descricao, data):
    """Põe (ou atualiza) a revisão emitida em "revisoes" do PAG_Projeto.json, na ordem em que foram emitidas."""
    with open(caminho, encoding='utf-8-sig') as f:
        d = json.load(f)
    revs = [r for r in d.get('revisoes', []) if r.get('rev') != rev]
    revs.append({'rev': rev, 'descricao': descricao, 'data': data})
    d['revisoes'] = revs
    with open(caminho, 'w', encoding='utf-8') as f:
        json.dump(d, f, ensure_ascii=False, indent=2)
        f.write('\n')
    print('revisões no ' + os.path.basename(caminho) + ': ' + ', '.join(r['rev'] for r in revs))


if __name__ == '__main__':
    import sys
    if len(sys.argv) == 6 and sys.argv[1] == 'revisao':
        gravar_revisao(*sys.argv[2:])
    else:
        sys.exit('uso: python pag_projeto.py revisao <PAG_Projeto.json> <rev> <descrição> <dd/mm/aaaa>')
