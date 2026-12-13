"""Prepara cópia SMLX com arcos de chapas verificados contra o plano do Revit.

Não altera o original, não modifica recortes e não substitui validação no AS.
"""
from pathlib import Path
import copy
import json
import math
import os
import re
import sys
import uuid
import xml.etree.ElementTree as ET
import zipfile

# 28/10/2026 (ETAPAS.md, E-FRAGIL): eixo "vertical" com tolerância, não igualdade exata com [0,0,+-1] (um ruído numérico fazia
# a chapa sumir da conferência sem aviso). As direções ex/ez do plano têm 6 casas desde 28/10/2026 (arredondamento de até
# 7e-7 rad, CONTRATO_REVIT_AS.md): 1e-5 por componente cobre esse ruído com folga e desloca o eixo só 0,1 mm a 10 m de altura,
# bem dentro da tolerância de 1 mm dos centros dos arcos.
TOL_EIXO = 1e-5


def numero(v):
    return isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v)


def vertical(ez):
    return (isinstance(ez, list) and len(ez) == 3 and all(numero(c) for c in ez)
            and abs(ez[0]) <= TOL_EIXO and abs(ez[1]) <= TOL_EIXO and abs(abs(ez[2]) - 1) <= TOL_EIXO)


def eixos_do_plano(plan):
    """(eixos [(x, y, raio)] dos anéis/cones de eixo vertical, avisos): toda chapa anel/cone que fica fora gera aviso."""
    axes, avisos = [], []
    for n, item in enumerate(plan.get('chapas', []), 1):
        if not isinstance(item, dict) or item.get('tipo') not in ('anel', 'cone'):
            continue
        nome = f"chapa {item.get('id') or '#' + str(n)} ({item['tipo']})"
        if len(item.get('o') or []) != 3:
            avisos.append(f'{nome}: origem "o" incompleta - fora da conferência dos arcos')
            continue
        if not vertical(item.get('ez')):
            avisos.append(f'{nome}: eixo ez={item.get("ez")} não é vertical (tolerância {TOL_EIXO:g} por componente) - fora da conferência dos arcos')
            continue
        diametros = [d for d in (item.get('d'), item.get('d1'), item.get('d2')) if numero(d) and d > 0]
        if not diametros:
            avisos.append(f'{nome}: sem diâmetro válido (d, d1 ou d2) - fora da conferência dos arcos')
            continue
        for diameter in diametros:
            axes.append((float(item['o'][0]), float(item['o'][1]), diameter / 2))
    return axes, avisos


def pos(node):
    return tuple(float(node.find('.//' + axis).get('double')) * 1000 for axis in ('m_dfX', 'm_dfY', 'm_dfZ'))


def members(obj):
    result = {}
    stack = [obj]
    while stack:
        current = stack.pop()
        for child in current:
            if child.tag == 'Members':
                for field in child: result.setdefault(field.tag, field)
            elif child.tag == 'Object': stack.append(child)
    return result


MARCA_OBJETO = re.compile(rb'<(/?)Object\b[^>]*?(/?)>')


def tirar_parafusos_soltos(xml):
    """(xml, quantos): remove os CGREXBoltPattern soltos, sem peça ligada (m_tabConnectedObjects_SIZE = 0) e que nenhum outro objeto cita.
    29/10/2026 (tanque de aquecimento): parafusos de gambiarra no Revit (usados como furo oblongo no tubo) viram, no AS, parafusos soltos
    ao lado do tubo. Um parafuso de ligação de verdade cita as peças que liga, e fica."""
    root = ET.fromstring(xml)
    soltos = []
    for obj in root.findall('Object'):
        if obj.get('class') != 'CGREXBoltPattern': continue
        ligados = obj.find('.//m_tabConnectedObjects_SIZE'); ident = obj.find('.//m_nID')
        if ligados is None or ident is None or ligados.get('long') != '0': continue
        if xml.count(('m_nID long="' + ident.get('long') + '"').encode('ascii')) != 1: continue
        soltos.append(ident.get('long'))
    removidos = 0
    for ident in soltos:
        inicio = xml.find(b'<Object class="CGREXBoltPattern"', 0)
        while inicio >= 0:
            fim = _fim_do_objeto(xml, inicio)
            if ('m_nID long="' + ident + '"').encode('ascii') in xml[inicio:fim]:
                xml = xml[:inicio] + xml[fim:]; removidos += 1; break
            inicio = xml.find(b'<Object class="CGREXBoltPattern"', fim)
    return xml, removidos


def _fim_do_objeto(xml, inicio):
    """Posição logo depois do </Object> que fecha o <Object> que começa em inicio (conta os Object aninhados)."""
    nivel = 0
    for m in MARCA_OBJETO.finditer(xml, inicio):
        if m.group(1): nivel -= 1
        elif not m.group(2): nivel += 1
        if nivel == 0: return m.end()
    raise ValueError('Objeto do SMLX sem fechamento; nada foi criado.')


def corrigir(source, plan_file, target, fechar_cantoneiras=False, fechar_aneis=False):
    """fechar_aneis (31/10/2026, usuário: "esse círculo calandrado era para ser em 360 graus, igual no Revit", anel U 3" da plataforma
    da escada marinheiro): o Revit não fecha uma viga curva em 360° e exporta o anel com a emenda de ~1,5 mm e dois cortes nas pontas;
    no AS ele fica aberto. Fecha QUALQUER perfil curvo horizontal quase fechado (emenda <= 2 mm, os dois cortes na origem, recuo final
    <= 2 mm), sem exigir eixo de chapa anel/cone no plano. Usado só quando o plano não tem anel/cone (plataforma); no tanque a opção
    fechar_cantoneiras continua como era (só cantoneira, só no eixo de uma chapa)."""
    source, plan_file, target = map(Path, (source, plan_file, target))
    if source.resolve() == target.resolve() or target.exists():
        raise ValueError('O destino já existe ou é o original; nada foi sobrescrito.')
    plan = json.loads(plan_file.read_text(encoding='utf-8-sig'))
    axes, avisos = eixos_do_plano(plan)
    if not axes and not fechar_aneis:
        raise ValueError('Plano sem eixos cilíndricos verticais para conferência.' + (' Chapas ignoradas: ' + '; '.join(avisos) + '.' if avisos else ''))
    with zipfile.ZipFile(source) as src:
        entries = src.infolist()
        xmls = [i.filename for i in entries if i.filename.startswith('Contents/') and i.filename.endswith('.xml')]
        if len(xmls) != 1: raise ValueError('SMLX sem XML principal único.')
        contents = {i.filename: src.read(i) for i in entries}
        xml = contents[xmls[0]]
        root = ET.fromstring(xml)
        replacements = {}
        for plate in root.iter('Object'):
            if plate.get('class') != 'CGREXPlate': continue
            surface = next((x for x in plate if x.tag == 'Object' and x.get('class') == 'CGREXSurface'), None)
            member = next((x for x in surface if x.tag == 'Members'), None) if surface is not None else None
            if member is None: continue
            n_el = member.find('m_pNormal'); n = pos(n_el) if n_el is not None else None
            if not n or abs(n[0]) > 0.001 or abs(n[1]) > 0.001 or abs(n[2] - 1000) > 0.001: continue
            count = int(member.find('m_tabGeometryPoints_SIZE').get('long'))
            if count < 3: continue
            points = [pos(member.find(f'm_tabGeometryPoints_{i}')) for i in range(count)]
            for i in range(count):
                el = member.find(f'm_tabBulges_{i}')
                if el is None or 'double' not in el.attrib: continue
                raw = el.get('double'); b = float(raw)
                if not math.isfinite(b) or abs(b) <= 1: continue
                a, z = points[i], points[(i + 1) % count]
                dx, dy = z[0] - a[0], z[1] - a[1]
                if math.hypot(dx, dy) < 1e-6: continue
                def center(value):
                    k = (1 - value * value) / (4 * value)
                    return ((a[0] + z[0]) / 2 - dy * k, (a[1] + z[1]) / 2 + dx * k)
                old, new = center(b), center(-b)
                radius = math.hypot(a[0] - new[0], a[1] - new[1])
                fits = [(x, y, r) for x, y, r in axes if math.hypot(new[0]-x, new[1]-y) <= 1.0 and abs(radius-r) <= max(1.0, r * 0.02)]
                if not fits or any(math.hypot(old[0]-x, old[1]-y) <= 1.0 for x, y, _ in fits): continue
                key = f'm_tabBulges_{i} double="{raw}"'.encode('ascii')
                inverted = raw[1:] if raw.startswith('-') else '-' + raw
                value = f'm_tabBulges_{i} double="{inverted}"'.encode('ascii')
                record = replacements.setdefault(key, {'value': value, 'count': 0})
                if record['value'] != value: raise ValueError('Arcos ambíguos; nada foi alterado.')
                record['count'] += 1
        for old, entry in replacements.items():
            if xml.count(old) != entry['count']:
                raise ValueError('Arcos com mesmo valor não puderam ser identificados sem ambiguidade.')
            xml = xml.replace(old, entry['value'])
        closed = 0; aneis = 0
        if fechar_cantoneiras or fechar_aneis:
            objects = list(root.findall('Object'))
            sections = {}
            planes = set()
            for obj in objects:
                mm = members(obj); ident = mm.get('m_nID')
                if ident is None: continue
                if obj.get('class') == 'CGREXSection':
                    standard = mm.get('m_strStandard')
                    sections[ident.get('long')] = '' if standard is None else standard.get('string', '')
                elif obj.get('class') == 'CGREXCuttingPlane':
                    origin = mm.get('m_pCoordinateSystem')
                    origin = origin.find('.//m_pOrigin') if origin is not None else None
                    if origin is not None and math.sqrt(sum(x*x for x in pos(origin))) <= 2.0:
                        planes.add(ident.get('long'))
            cutback_counts = {}
            for obj in objects:
                if obj.get('class') != 'CGREXBeam': continue
                mm = members(obj); section = mm.get('m_pSectionStart')
                section_id = section.find('.//m_nID').get('long') if section is not None else None
                cantoneira = 'CANTONEIRA' in sections.get(section_id, '').upper()
                if not (fechar_aneis or (fechar_cantoneiras and cantoneira)): continue
                start, end, bulge = (mm.get('m_pCADStart'), mm.get('m_pCADEnd'), mm.get('m_pCADBulge'))
                normal = mm.get('m_pNormal')
                if any(x is None for x in (start, end, bulge, normal)): continue
                a, z, v, n = pos(start), pos(end), pos(bulge), pos(normal)
                if abs(n[0]) > .001 or abs(n[1]) > .001 or abs(n[2] - 1000) > .001: continue
                ux, uy = z[0]-a[0], z[1]-a[1]
                if not (1e-4 < math.hypot(ux, uy) <= 2 and abs(z[2]-a[2]) <= .01): continue
                vx, vy = ux/2+v[0], uy/2+v[1]
                det = 2*(ux*vy-uy*vx)
                if abs(det) < 1e-8: continue
                u2, v2 = ux*ux+uy*uy, vx*vx+vy*vy
                cx, cy = a[0]+(u2*vy-v2*uy)/det, a[1]+(ux*v2-vx*u2)/det
                radius = math.hypot(cx-a[0], cy-a[1])
                no_eixo = any(math.hypot(cx-x, cy-y) <= 1 and abs(radius-r) <= max(1.0, r*.02) for x,y,r in axes)
                pela_cantoneira = fechar_cantoneiras and cantoneira and no_eixo
                if not (pela_cantoneira or fechar_aneis): continue
                count = mm.get('m_tabCutOuts_SIZE')
                if count is None or count.get('long') != '2': continue
                refs = [mm.get('m_tabCutOuts_'+str(i)) for i in range(2)]
                if any(x is None or x.find('.//m_nID') is None for x in refs): continue
                ids = [x.find('.//m_nID').get('long') for x in refs]
                if any(x not in planes for x in ids): continue
                end_cut = mm.get('m_dfCutBackEnd')
                if end_cut is None or not (0 <= float(end_cut.get('double')) * 1000 <= 2): continue
                old = '<m_tabCutOuts_SIZE long="2"/>'
                for index, ident in enumerate(ids):
                    old += ('<m_tabCutOuts_'+str(index)+' class="CGREXObjectReference" version="1"><Members version="1">'
                            '<m_nID long="'+ident+'"/><m_nSubID long="0"/></Members></m_tabCutOuts_'+str(index)+'>')
                old = old.encode('ascii')
                if xml.count(old) != 1: raise ValueError('Cortes da cantoneira não puderam ser identificados sem ambiguidade.')
                xml = xml.replace(old, b'<m_tabCutOuts_SIZE long="0"/>')
                raw = end_cut.get('double')
                if float(raw) != 0:
                    key = ('m_dfCutBackEnd double="'+raw+'"').encode('ascii')
                    cutback_counts[key] = cutback_counts.get(key, 0) + 1
                if pela_cantoneira: closed += 1
                else: aneis += 1
            for old, count in cutback_counts.items():
                if xml.count(old) != count: raise ValueError('Recuos iguais em outros objetos; nada foi criado.')
                xml = xml.replace(old, b'm_dfCutBackEnd double="0.00000000"')
        xml, parafusos = tirar_parafusos_soltos(xml)
        if not replacements and not closed and not aneis and not parafusos: raise ValueError('Nenhum arco, cantoneira, anel ou parafuso solto pôde ser confirmado; nada foi criado.')
        ET.fromstring(xml)
        target.parent.mkdir(parents=True, exist_ok=True)
        # 28/10/2026 (ETAPAS.md, E-FRAGIL): grava num temporário ao lado do destino e só lhe dá o nome final depois da
        # conferência. Se a conferência falhar (ou qualquer erro), o temporário é apagado e nada fica no disco; antes a cópia
        # não conferida ficava com o nome do destino.
        tmp = target.with_name(f'{target.name}.{uuid.uuid4().hex[:8]}.tmp')
        try:
            with zipfile.ZipFile(tmp, 'x') as dst:
                for info in entries:
                    dst.writestr(copy.copy(info), xml if info.filename == xmls[0] else contents[info.filename])
            with zipfile.ZipFile(tmp) as result:
                if result.testzip() or any(result.read(name) != data for name, data in contents.items() if name != xmls[0]):
                    raise ValueError('Cópia não pôde ser conferida.')
            if target.exists(): raise ValueError('O destino apareceu durante o preparo; nada foi sobrescrito.')
            os.rename(tmp, target)                     # no Windows o rename também não substitui um destino existente
        except BaseException:
            try: os.remove(tmp)
            except OSError: pass
            raise
    return {'arcos_corrigidos': sum(r['count'] for r in replacements.values()), 'cantoneiras_corrigidas': closed, 'arquivo': str(target),
            'avisos': avisos, 'parafusos_removidos': parafusos, 'aneis_fechados': aneis}


if __name__ == '__main__':
    try:
        if len(sys.argv) not in (4, 5) or (len(sys.argv) == 5 and sys.argv[4] not in ('--fechar-cantoneiras', '--fechar-aneis')):
            raise ValueError('Informe o SMLX, o plano JSON e o arquivo de saída.')
        opcao = sys.argv[4] if len(sys.argv) == 5 else ''
        resultado = corrigir(*sys.argv[1:4], fechar_cantoneiras=opcao == '--fechar-cantoneiras', fechar_aneis=opcao == '--fechar-aneis')
        for aviso in resultado['avisos']: print('AVISO: ' + aviso, file=sys.stderr)   # o JSON também os leva (chave "avisos")
        print(json.dumps(resultado, ensure_ascii=False))
    except (OSError, ValueError, KeyError, ET.ParseError, zipfile.BadZipFile) as error:
        print('Não foi possível preparar a cópia: ' + str(error), file=sys.stderr)
        raise SystemExit(2)
