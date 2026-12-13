# -*- coding: utf-8 -*-
"""
Spec padrão BIM Engineering Suite de tubulação GALVANIZADA ROSCADA BSP para o AutoCAD Plant 3D 2027: "PAG-GALV-BSP".
(Usada no ar comprimido de serviço PRJ0001; serve para qualquer linha galvanizada roscada: ar, água de serviço etc.)

Conteúdo (DN 1/2" a 4"):
  - tubo aço carbono galvanizado ABNT NBR 5580 classe PESADA, rosca BSP (NBR NM ISO 7-1), barra 6 m
  - conexões TUPY BSP de ferro maleável galvanizado (NBR 6943 / ISO 49 / EN 10242),
    medidas do "CATALOGO_TUPY_Conexões Galvanizada.pdf" (Documents\\Tabelas e catálogos):
      fig. 90 cotovelo 90° | 120 cotovelo 45° | 130 tê | 130R tê de redução | 270 luva | 240 luva de redução
      340 união assento cônico de ferro | 241 bucha de redução | 280 niple duplo | 301 tampão | 291 bujão
  - válvula esfera tripartida BSP classe 300 (1/2" a 2"; 3/4" e 1 1/2" com a medida das famílias do Revit)
  - tabela de derivação: tê 130 (mesmo DN) e tê de redução 130R (DN menor, quando a TUPY fabrica); fora disso,
    tê 130 + bucha 241.
Peças importadas do catálogo ASME do Plant (B16.3 150 lb FPT, MSS SP-83, B16.11) com a geometria trocada pela TUPY.
A spec base (PN01CB2S01) só fornece a estrutura do banco: todas as peças de solda dela são REMOVIDAS.
Nunca altera arquivos do Plant 3D (o catálogo é aberto somente leitura); trabalha numa cópia.

Convenção de geometria do catálogo ASME do Plant (conferida nos B16.3: tê de redução 1 1/2"x3/4" dá 38,6/44,5 mm,
TUPY 130R dá 38/44):
  porta = fundo da rosca (onde o tubo termina);  I = engajamento (TUPY: K = comprimento útil da rosca)
  cotovelo CPB_OFOF: L1 = centro-face (A)     | tê/cruzeta: L = centro-porta (A - K), L12 = cubo
  luva CPP_OFOF / luva red. CPJRC: L = entre portas (A - K1 - K2), L1/L2 = cubo
  tampão CPC_OF: L = comprimento total | niple CYLSTACK003: L1 + L2 + L3 = comprimento total
  !! NÃO ENSAIADO NO PLANT AINDA: conferir com um PCF de teste antes de usar em projeto.

Uso:  python -I gerar_spec_galv.py [pasta_saida]
"""
import copy
import datetime
import math
import os
import re
import shutil
import sqlite3
import sys
import unicodedata
import uuid
import xml.etree.ElementTree as ET
import zipfile

BASE_DIR = r"C:\AutoCAD Plant 3D 2027 Content\CPak ASME"
BASE = "PN01CB2S01"
CATALOGO = os.path.join(BASE_DIR, "ASME Pipes and Fittings Catalog.pcat")
NOME = "PAG-GALV-BSP"
PREFIXO = "PAG-GB"
DESCRICAO = ("BIM Engineering Suite - Tubulacao galvanizada roscada BSP - tubo ABNT NBR 5580 classe pesada galvanizado + "
             "conexoes TUPY BSP ferro maleavel galvanizado (NBR 6943) - 1/2in a 4in")
MM = 1 / 25.4
NORMA_TUPY = 'FERRO MALEÁVEL GALVANIZADO; ROSCA BSP (ABNT NBR NM ISO 7-1); TUPY BSP; ABNT NBR 6943 / ISO 49 / EN 10242.'

DN = [0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0, 4.0]
TXT = {0.5: '1/2"', 0.75: '3/4"', 1.0: '1"', 1.25: '1 1/4"', 1.5: '1 1/2"', 2.0: '2"', 2.5: '2 1/2"', 3.0: '3"', 4.0: '4"'}
OD_PLANT = {0.5: 0.84, 0.75: 1.05, 1.0: 1.315, 1.25: 1.66, 1.5: 1.9, 2.0: 2.375, 2.5: 2.875, 3.0: 3.5, 4.0: 4.5}

# ---------------------------------------------------------------- dados TUPY (mm)
K = {0.5: 13.2, 0.75: 14.5, 1.0: 16.8, 1.25: 19.1, 1.5: 19.1, 2.0: 23.4, 2.5: 26.7, 3.0: 29.8, 4.0: 35.8}   # p. 25
TUBO_P = {0.5: (21.3, 3.00, 1.35), 0.75: (26.9, 3.00, 1.76), 1.0: (33.7, 3.75, 2.77), 1.25: (42.4, 3.75, 3.57),
          1.5: (48.3, 3.75, 4.12), 2.0: (60.3, 4.50, 6.19), 2.5: (76.1, 4.50, 7.95), 3.0: (88.9, 4.50, 9.37),
          4.0: (114.3, 5.60, 15.01)}                                   # NBR 5580 classe P: DE, parede, kg/m (preto)
COT90 = {0.5: 28, 0.75: 33, 1.0: 38, 1.25: 45, 1.5: 50, 2.0: 58, 2.5: 69, 3.0: 78, 4.0: 96}      # fig. 90  A
COT45 = {0.5: 22, 0.75: 25, 1.0: 28, 1.25: 33, 1.5: 36, 2.0: 43, 2.5: 50, 3.0: 55, 4.0: 66}      # fig. 120 A
TE = {0.5: 28, 0.75: 33, 1.0: 38, 1.25: 45, 1.5: 50, 2.0: 58, 2.5: 69, 3.0: 78, 4.0: 96}         # fig. 130 A
# fig. 130R (tronco x derivação): (A tronco centro-face, B derivação centro-face)
TE_RED = {(0.75, 0.5): (30, 31), (1.0, 0.5): (32, 34), (1.0, 0.75): (35, 36),
          (1.25, 0.5): (34, 38), (1.25, 0.75): (36, 41), (1.25, 1.0): (40, 42),
          (1.5, 0.5): (36, 42), (1.5, 0.75): (38, 44), (1.5, 1.0): (42, 46), (1.5, 1.25): (46, 48),
          (2.0, 0.5): (38, 48), (2.0, 0.75): (40, 50), (2.0, 1.0): (44, 52), (2.0, 1.25): (48, 54), (2.0, 1.5): (52, 55),
          (2.5, 1.0): (47, 60), (2.5, 1.25): (52, 62), (2.5, 1.5): (55, 63), (2.5, 2.0): (61, 66),
          (3.0, 1.0): (51, 67), (3.0, 1.25): (55, 70), (3.0, 1.5): (58, 71), (3.0, 2.0): (64, 73), (3.0, 2.5): (72, 76),
          (4.0, 2.0): (70, 86), (4.0, 2.5): (78, 90), (4.0, 3.0): (84, 92)}
LUVA = {0.5: 36, 0.75: 39, 1.0: 45, 1.25: 50, 1.5: 55, 2.0: 65, 2.5: 74, 3.0: 80, 4.0: 94}       # fig. 270 A
LUVA_RED = {(0.75, 0.5): 39, (1.0, 0.5): 45, (1.0, 0.75): 45, (1.25, 0.5): 50, (1.25, 0.75): 50, (1.25, 1.0): 50,
            (1.5, 0.75): 55, (1.5, 1.0): 55, (1.5, 1.25): 55, (2.0, 1.0): 65, (2.0, 1.25): 65, (2.0, 1.5): 65,
            (2.5, 1.5): 74, (2.5, 2.0): 74, (3.0, 1.5): 80, (3.0, 2.0): 80, (3.0, 2.5): 80,
            (4.0, 2.0): 94, (4.0, 2.5): 94, (4.0, 3.0): 94}                                       # fig. 240 A
UNIAO = {0.5: (48, 41), 0.75: (52, 50), 1.0: (58, 55), 1.25: (65, 70), 1.5: (70, 75), 2.0: (78, 90),
         2.5: (85, 110), 3.0: (95, 130), 4.0: (110, 150)}                                         # fig. 340 A, S
BUCHA = {(0.75, 0.5): (26, 30), (1.0, 0.5): (29, 36), (1.0, 0.75): (29, 36),
         (1.25, 0.5): (31, 46), (1.25, 0.75): (31, 46), (1.25, 1.0): (31, 46),
         (1.5, 0.5): (31, 50), (1.5, 0.75): (31, 50), (1.5, 1.0): (31, 50), (1.5, 1.25): (31, 50),
         (2.0, 0.5): (35, 65), (2.0, 0.75): (35, 65), (2.0, 1.0): (35, 65), (2.0, 1.25): (35, 65), (2.0, 1.5): (35, 65),
         (2.5, 1.0): (40, 80), (2.5, 1.25): (40, 80), (2.5, 1.5): (40, 80), (2.5, 2.0): (40, 80),
         (3.0, 1.5): (44, 95), (3.0, 2.0): (44, 95), (3.0, 2.5): (44, 95),
         (4.0, 2.0): (51, 120), (4.0, 2.5): (51, 120), (4.0, 3.0): (51, 120)}                    # fig. 241 A, S
NIPLE = {0.5: (44, 27), 0.75: (47, 32), 1.0: (53, 41), 1.25: (57, 50), 1.5: (59, 55), 2.0: (68, 70),
         2.5: (75, 85), 3.0: (83, 100), 4.0: (95, 130)}                                           # fig. 280 H, S
TAMPAO = {0.5: 23, 0.75: 25, 1.0: 29, 1.25: 31, 1.5: 31, 2.0: 38, 2.5: 42, 3.0: 46, 4.0: 56}     # fig. 301 A
BUJAO = {0.5: (24, 11), 0.75: (27, 17), 1.0: (30, 19), 1.25: (35, 22), 1.5: (36, 22), 2.0: (45, 27),
         2.5: (51, 32), 3.0: (57, 36), 4.0: (71, 41)}                                             # fig. 291 A, S
# PESO TUPY galvanizado (coluna "Galv. g" do catálogo), em gramas -> gravado em kg com WeightUnit KG (06/11/2026:
# a lista de materiais passou a calcular o peso pela spec; o peso do catálogo ASME era em LB e de outra peça)
P_COT90 = {0.5: 90, 0.75: 138, 1.0: 215, 1.25: 328, 1.5: 471, 2.0: 714, 2.5: 1138, 3.0: 1730, 4.0: 2875}
P_COT45 = {0.5: 72, 0.75: 111, 1.0: 165, 1.25: 269, 1.5: 390, 2.0: 511, 2.5: 905, 3.0: 1155, 4.0: 1966}
P_TE = {0.5: 138, 0.75: 212, 1.0: 326, 1.25: 464, 1.5: 588, 2.0: 902, 2.5: 1587, 3.0: 2065, 4.0: 4182}
P_TE_RED = {(0.75, 0.5): 181, (1.0, 0.5): 233, (1.0, 0.75): 252, (1.25, 0.5): 307, (1.25, 0.75): 328, (1.25, 1.0): 371,
            (1.5, 0.5): 390, (1.5, 0.75): 405, (1.5, 1.0): 451, (1.5, 1.25): 556, (2.0, 0.5): 545, (2.0, 0.75): 589,
            (2.0, 1.0): 667, (2.0, 1.25): 729, (2.0, 1.5): 793, (2.5, 1.0): 933, (2.5, 1.25): 1176, (2.5, 1.5): 1257,
            (2.5, 2.0): 1473, (3.0, 1.0): 1276, (3.0, 1.25): 1228, (3.0, 1.5): 1509, (3.0, 2.0): 1716, (3.0, 2.5): 1931,
            (4.0, 2.0): 2347, (4.0, 2.5): 2692, (4.0, 3.0): 3307}
P_LUVA = {0.5: 62, 0.75: 104, 1.0: 164, 1.25: 231, 1.5: 286, 2.0: 431, 2.5: 712, 3.0: 1113, 4.0: 1672}
P_LUVA_RED = {(0.75, 0.5): 95, (1.0, 0.5): 123, (1.0, 0.75): 142, (1.25, 0.5): 213, (1.25, 0.75): 208, (1.25, 1.0): 229,
              (1.5, 0.75): 284, (1.5, 1.0): 256, (1.5, 1.25): 260, (2.0, 1.0): 373, (2.0, 1.25): 401, (2.0, 1.5): 405,
              (2.5, 1.5): 579, (2.5, 2.0): 620, (3.0, 1.5): 795, (3.0, 2.0): 912, (3.0, 2.5): 870,
              (4.0, 2.0): 1535, (4.0, 2.5): 1595, (4.0, 3.0): 1687}
P_UNIAO = {0.5: 172, 0.75: 272, 1.0: 365, 1.25: 619, 1.5: 751, 2.0: 1136, 2.5: 1776, 3.0: 2607, 4.0: 3494}
P_BUCHA = {(0.75, 0.5): 50, (1.0, 0.5): 102, (1.0, 0.75): 86, (1.25, 0.5): 200, (1.25, 0.75): 183, (1.25, 1.0): 146,
           (1.5, 0.5): 261, (1.5, 0.75): 236, (1.5, 1.0): 201, (1.5, 1.25): 124, (2.0, 0.5): 412, (2.0, 0.75): 405,
           (2.0, 1.0): 416, (2.0, 1.25): 352, (2.0, 1.5): 288, (2.5, 1.0): 622, (2.5, 1.25): 644, (2.5, 1.5): 604,
           (2.5, 2.0): 500, (3.0, 1.5): 921, (3.0, 2.0): 969, (3.0, 2.5): 642, (4.0, 2.0): 1711, (4.0, 2.5): 1752,
           (4.0, 3.0): 1484}
P_NIPLE = {0.5: 68, 0.75: 108, 1.0: 178, 1.25: 256, 1.5: 332, 2.0: 585, 2.5: 953, 3.0: 946, 4.0: 1888}
P_TAMPAO = {0.5: 54, 0.75: 87, 1.0: 107, 1.25: 172, 1.5: 231, 2.0: 323, 2.5: 557, 3.0: 812, 4.0: 1349}
P_BUJAO = {0.5: 36, 0.75: 55, 1.0: 83, 1.25: 138, 1.5: 161, 2.0: 303, 2.5: 538, 3.0: 769, 4.0: 1548}
# VÁLVULA esfera tripartida passagem plena, corpo aço-carbono WCB, roscada, 1000 WOG (g): ficha Genebre 2034N rev. 7
# (06/11/2026). Antes ficava o peso da válvula ASME "Ball Valve, Full Bore, 300 LB, SW" da base (forjada, solda de
# encaixe): 1,37 kg em 3/4" e 3,64 kg em 1 1/2", ~2x o real. Trocar pelo do fornecedor escolhido quando houver.
P_VALV = {0.5: 390, 0.75: 610, 1.0: 860, 1.25: 1370, 1.5: 2040, 2.0: 3740}


def kg(g):
    return {'Weight': round(g / 1000.0, 3), 'WeightUnit': 'KG'}


# válvula esfera tripartida: entre portas (mm); 3/4" e 1 1/2" = famílias TraceParts do Revit (V1/V2), demais = base Plant
VALV_ENTRE_PORTAS = {0.75: 40.0, 1.5: 122.0}


def ticks():
    return int((datetime.datetime(2026, 11, 5) - datetime.datetime(1, 1, 1)).total_seconds() * 1e7)


_NS = uuid.UUID('3b8e0c52-71d4-4f0e-9a1c-5041c0a1a171')
_seq = [0]


def g():
    _seq[0] += 1
    return uuid.uuid5(_NS, f'{NOME}-{_seq[0]}').bytes_le


def pol(mm):
    return round(mm * MM, 4)


def nd_txt(d1, d2=None):
    return TXT[d1] + (f' x {TXT[d2]}' if d2 and d2 != d1 else '')


def item_code(curto, d1, d2=None):
    a = f'{d1:g}'.replace('.', 'P')
    b = f'X{d2:g}'.replace('.', 'P') if d2 and d2 != d1 else ''
    curto = unicodedata.normalize('NFKD', curto).encode('ascii', 'ignore').decode()
    return f'{PREFIXO}-' + re.sub(r'[^A-Z0-9]+', '-', curto.upper()).strip('-') + f'-{a}{b}'


def geo_set(geo, **kv):
    for k, v in kv.items():
        if re.search(rf'(^|,){k}=', geo):
            geo = re.sub(rf'(^|,){k}=[0-9.\-]+', rf'\g<1>{k}={v}', geo)
        else:
            geo += f',{k}={v}'
    return geo


def uri(p):
    return 'file:/' + os.path.abspath(p).replace(os.sep, '/').replace(' ', '%20')


class Spec:
    def __init__(self, caminho):
        self.con = sqlite3.connect(uri(caminho), uri=True)
        self.cur = self.con.cursor()
        self.cur.execute("attach database ? as cat", (uri(CATALOGO) + '?mode=ro',))
        self.base_tables = dict(self.cur.execute("select TableName, BaseTable from main.PnPTables"))
        self.fisicas = {r[0] for r in self.cur.execute("select name from main.sqlite_master where type='table'")}
        self.novas = set()

    def q(self, s, a=()):
        return self.cur.execute(s, a).fetchall()

    def novo_id(self):
        self.cur.execute("insert into main.PnPSys_PnPBase_PnPID(d) values (null)")
        return self.cur.lastrowid

    def novo_rel(self):
        self.cur.execute("insert into main.PnPSys_RelationshipSystem_PnPID(d) values (null)")
        return self.cur.lastrowid

    def cadeia(self, classe):
        out, c = [], classe
        while c and c not in ('EngineeringItems', 'PnPBase'):
            if c in self.fisicas:
                out.append(c)
            c = self.base_tables.get(c)
        return out

    def copiar_linha(self, origem_db, tabela, pid_origem, pid_novo, alterar=None):
        cols_dst = [r[1] for r in self.cur.execute(f"pragma main.table_info({tabela})")]
        cols_src = [r[1] for r in self.cur.execute(f"pragma {origem_db}.table_info({tabela})")]
        if not cols_src:
            return
        row = self.cur.execute(f"select * from {origem_db}.{tabela} where PnPID=?", (pid_origem,)).fetchone()
        if row is None:
            return
        d = dict(zip(cols_src, row))
        d['PnPID'] = pid_novo
        for k, v in (alterar or {}).items():
            if k in cols_dst:
                d[k] = v
        cols = [c for c in cols_dst if c in d]
        self.cur.execute(f"insert into main.{tabela} ({','.join(cols)}) values ({','.join('?' * len(cols))})",
                         [d[c] for c in cols])

    def importar(self, origem_db, origem, item, portas=None, classe_tab=None, familia=None):
        classe = self.q(f"select PnPClassName from {origem_db}.PnPBase where PnPID=?", (origem,))[0][0]
        pid = self.novo_id()
        self.cur.execute("insert into main.PnPBase values (?,?,0,0,?,?)", (pid, classe, g(), ticks()))
        fam = familia or g()
        alt = dict((portas or {}).get('*', {}))   # a porta S1 fica na própria linha de EngineeringItems
        alt.update((portas or {}).get('S1', {}))
        alt.update(item)
        alt.update({'PartFamilyId': fam, 'CatalogPartFamilyId': fam, 'SizeRecordId': g()})
        self.copiar_linha(origem_db, 'EngineeringItems', origem, pid, alt)
        for t in self.cadeia(classe):
            self.copiar_linha(origem_db, t, origem, pid, (classe_tab or {}).get(t))
        for porta, nome in self.q(f"select Port, Name from {origem_db}.PartPort where Part=?", (origem,)):
            ppid = self.novo_id()
            self.cur.execute("insert into main.PnPBase values (?,?,0,0,?,?)", (ppid, 'Port', g(), ticks()))
            a = dict((portas or {}).get('*', {}))
            a.update((portas or {}).get(nome, {}))
            a['SizeRecordId'] = g()
            self.copiar_linha(origem_db, 'Port', porta, ppid, a)
            nrel = self.novo_rel()
            self.cur.execute("insert into main.PartPort values (?,?,?,?,?,?)", (nrel, g(), ticks(), pid, ppid, nome))
            self.cur.execute("insert into main.PnPRowRelations values (?,?,?)", (pid, nrel, 'PartPort'))
            self.cur.execute("insert into main.PnPRowRelations values (?,?,?)", (ppid, nrel, 'PartPort'))
            self.novas.add(ppid)
        self.novas.add(pid)
        return pid, fam

    def apagar_base(self):
        """Remove todas as peças que não foram criadas aqui (as de solda da PN01CB2S01)."""
        velhas = [r[0] for r in self.q("select PnPID from main.EngineeringItems") if r[0] not in self.novas]
        portas = [r[0] for r in self.q("select Port from main.PartPort where Part in (%s)" % ','.join(map(str, velhas)))] if velhas else []
        alvo = velhas + portas
        tabs = [t for t in self.fisicas if t not in ('PnPBase', 'PartPort', 'PnPRowRelations') and
                'PnPID' in [r[1] for r in self.cur.execute(f"pragma main.table_info({t})")] and
                (self.base_tables.get(t) is not None or t in ('EngineeringItems', 'Port'))]
        for i in range(0, len(alvo), 500):
            lote = ','.join(map(str, alvo[i:i + 500]))
            rels = [r[0] for r in self.q(f"select PnPID from main.PartPort where Part in ({lote}) or Port in ({lote})")]
            for t in tabs:
                self.cur.execute(f"delete from main.{t} where PnPID in ({lote})")
            if rels:
                rl = ','.join(map(str, rels))
                self.cur.execute(f"delete from main.PartPort where PnPID in ({rl})")
                self.cur.execute(f"delete from main.PnPRowRelations where RELID in ({rl})")
            self.cur.execute(f"delete from main.PnPRowRelations where ROWID in ({lote})")
            self.cur.execute(f"delete from main.PnPBase where PnPID in ({lote})")
        return len(velhas)


def cat_ids(s, desc, nd, s2=None):
    r = [x[0] for x in s.q("select PnPID from cat.EngineeringItems where PartFamilyLongDesc like ? and NominalDiameter=? order by PnPID", (desc + '%', nd))]
    if s2 is not None:
        r = [x for x in r if s.q("select 1 from cat.PartPort pp join cat.Port p on p.PnPID=pp.Port where pp.Part=? and pp.Name in ('S2','S3') "
                                 "and p.NominalDiameter=? and (pp.Name='S3' or not exists(select 1 from cat.PartPort q where q.Part=pp.Part and q.Name='S3'))", (x, s2))]
    return r


def geo_cat(s, pid):
    return s.q("select ContentGeometryParamDefinition from cat.EngineeringItems where PnPID=?", (pid,))[0][0]


def item_base(nome, curto, d1, d2=None, extra=None):
    d = {'PartFamilyLongDesc': f'{nome}; {NORMA_TUPY}', 'PartSizeLongDesc': f'{nome}; DN {nd_txt(d1, d2)}; {NORMA_TUPY}',
         'ShortDescription': curto, 'ItemCode': item_code(curto, d1, d2), 'MaterialCode': 'FERRO MALEAVEL GALV',
         'Material': 'MI GALV', 'CompatibleStandard': 'ABNT NBR 6943', 'PressureClass': None}
    d.update(extra or {})
    return d


def main(saida):
    os.makedirs(saida, exist_ok=True)
    pspc = os.path.join(saida, NOME + '.pspc')
    pspx = os.path.join(saida, NOME + '.pspx')
    for f in (pspc, pspx):
        if os.path.exists(f):
            os.remove(f)
    shutil.copy2(os.path.join(BASE_DIR, BASE + '.pspc'), pspc)
    s = Spec(pspc)
    log, falta = [], []

    s.cur.execute("update main.RepositoryDescriptor set Name=?, RepositoryID=?, Description=?",
                  (NOME, '{' + str(uuid.uuid5(_NS, NOME + '-repo')) + '}', DESCRICAO))
    s.cur.execute("update main.PnPDatabase set DBID=?", (g(),))
    for (pid,) in s.q("select PnPID from main.PnPBase where PnPID<>1"):
        s.cur.execute("update main.PnPBase set PnPGuid=? where PnPID=?", (g(), pid))
    for (rid,) in s.q("select PnPID from main.PartPort"):
        s.cur.execute("update main.PartPort set PnPGuid=? where PnPID=?", (g(), rid))

    fam = {}

    def porta_thd(nd, tipo='THDF'):
        return {'EndType': tipo, 'EngagementLength': pol(K[nd]) if tipo == 'THDF' else 0.0, 'PressureClass': None,
                'NominalDiameter': nd, 'MatchingPipeOd': OD_PLANT[nd]}

    # 1) TUBO galvanizado NBR 5580 classe P (clone do tubo da base; OD do Plant = ASME, casa com as conexões)
    for nd in DN:
        r = s.q("select PnPID from main.EngineeringItems where PartCategory='Pipe' and NominalDiameter=?", (nd,))
        # a base não tem 1 1/4" nem 2 1/2": clona o tubo de 1" e troca DN/DE nas portas e na geometria
        o = r[0][0] if r else s.q("select PnPID from main.EngineeringItems where PartCategory='Pipe' and NominalDiameter=1.0")[0][0]
        de, e, kgm = TUBO_P[nd]
        d = (f'TUBO; AÇO CARBONO GALVANIZADO; DN {TXT[nd]}; CLASSE PESADA; ROSCA BSP (ABNT NBR NM ISO 7-1) '
             f'NAS EXTREMIDADES; ABNT NBR 5580; BARRA 6 m')
        _, fam['tubo'] = s.importar('main', o, {
            'PartFamilyLongDesc': d.replace(f'DN {TXT[nd]}; ', ''), 'PartSizeLongDesc': d, 'ShortDescription': 'TUBO GALV',
            'ItemCode': item_code('TUBO GALV', nd), 'Schedule': 'P', 'MaterialCode': 'NBR 5580 GALV', 'Material': 'CS GALV',
            'CompatibleStandard': 'ABNT NBR 5580', 'NominalDiameter': nd, 'MatchingPipeOd': OD_PLANT[nd],
            'ContentGeometryParamDefinition': f'D={OD_PLANT[nd]},L=-1,OF=-1'},
            {'*': {'Schedule': 'P', 'WallThickness': pol(e), 'NominalDiameter': nd, 'MatchingPipeOd': OD_PLANT[nd]}},
            {'Pipe': {'LinearWeight': kgm, 'LinearWeightUnit': 'KG/M'}}, familia=fam.get('tubo'))
    log.append(f'tubo NBR 5580 classe P galvanizado: {len(DN)} DN')

    # 2) COTOVELOS 90 (fig. 90) e 45 (fig. 120): L1 = A (centro-face); arco com reta de ~K/2 na ponta
    for chave, tab, desc_cat, nome, curto, ang in (('cot90', COT90, 'ELBOW 90, 150 LB, FPT, ASME B16.3', 'COTOVELO 90°', 'COTOVELO 90', 90),
                                                   ('cot45', COT45, 'ELBOW 45, 150 LB, FPT, ASME B16.3', 'COTOVELO 45°', 'COTOVELO 45', 45)):
        for nd in DN:
            o = cat_ids(s, desc_cat, nd)[0]
            A = tab[nd]
            R = (A - 0.5 * K[nd]) / math.tan(math.radians(ang / 2))
            geo = geo_set(geo_cat(s, o), L1=pol(A), L2=pol(A), I1=pol(K[nd]), I2=pol(K[nd]), R=pol(R))
            _, fam[chave] = s.importar('cat', o, item_base(nome, curto, nd, extra={'ContentGeometryParamDefinition': geo, **kg((P_COT90 if chave == 'cot90' else P_COT45)[nd])}),
                                       {'*': porta_thd(nd)}, familia=fam.get(chave))
        log.append(f'{nome} TUPY: {len(DN)} DN')

    # 3) TÊ (fig. 130): L = A - K
    for nd in DN:
        o = cat_ids(s, 'TEE, 150 LB, FPT, ASME B16.3', nd)[0]
        Lp = pol(TE[nd] - K[nd])
        geo = geo_set(geo_cat(s, o), L1=Lp, L2=Lp, L3=Lp, I1=pol(K[nd]), I2=pol(K[nd]), I3=pol(K[nd]))
        _, fam['te'] = s.importar('cat', o, item_base('TÊ 90°', 'TE 90', nd, extra={'ContentGeometryParamDefinition': geo, **kg(P_TE[nd])}),
                                  {'*': porta_thd(nd)}, familia=fam.get('te'))
    log.append(f'tê 90 TUPY: {len(DN)} DN')

    # 4) TÊ DE REDUÇÃO (fig. 130R): tronco L = A - K(tronco), derivação L3 = B - K(deriv.)
    n = 0
    for (d1, d2), (A, B) in TE_RED.items():
        ids = cat_ids(s, 'TEE (RED), 150 LB, FPT, ASME B16.3', d1, s2=d2)
        if not ids:
            falta.append(f'tê de redução {nd_txt(d1, d2)} (sem modelo no catálogo do Plant)')
            continue
        geo = geo_set(geo_cat(s, ids[0]), L1=pol(A - K[d1]), L2=pol(A - K[d1]), L3=pol(B - K[d2]),
                      I1=pol(K[d1]), I2=pol(K[d1]), I3=pol(K[d2]))
        _, fam['tered'] = s.importar('cat', ids[0],
                                     item_base('TÊ DE REDUÇÃO 90°', 'TE RED', d1, d2, {'ContentGeometryParamDefinition': geo, **kg(P_TE_RED[(d1, d2)])}),
                                     {'*': porta_thd(d1), 'S3': porta_thd(d2)}, familia=fam.get('tered'))
        n += 1
    log.append(f'tê de redução TUPY: {n} combinações')

    # 5) LUVA (fig. 270): L = A - 2K, cubos = K
    for nd in DN:
        o = cat_ids(s, 'COUPLING, STRAIGHT, 150 LB, FPT, ASME B16.3', nd)[0]
        geo = geo_set(geo_cat(s, o), L=pol(LUVA[nd] - 2 * K[nd]), L1=pol(K[nd]), L2=pol(K[nd]), I1=pol(K[nd]), I2=pol(K[nd]))
        _, fam['luva'] = s.importar('cat', o, item_base('LUVA', 'LUVA', nd, extra={'ContentGeometryParamDefinition': geo, **kg(P_LUVA[nd])}),
                                    {'*': porta_thd(nd)}, familia=fam.get('luva'))
    log.append(f'luva TUPY: {len(DN)} DN')

    # 6) LUVA DE REDUÇÃO (fig. 240): L = A - K1 - K2
    n = 0
    for (d1, d2), A in LUVA_RED.items():
        ids = cat_ids(s, 'COUPLING, REDUCING, 150 LB, FPT, ASME B16.3', d1, s2=d2)
        if not ids:
            # catálogo do Plant não tem: clona a de mesmo d1 com outro d2 e troca a porta S2
            base = cat_ids(s, 'COUPLING, REDUCING, 150 LB, FPT, ASME B16.3', d1)
            if not base:
                falta.append(f'luva de redução {nd_txt(d1, d2)}')
                continue
            ids = base[-1:]
        geo = geo_set(geo_cat(s, ids[0]), D2=OD_PLANT[d2], L=pol(A - K[d1] - K[d2]), L1=pol(K[d1]), L2=pol(K[d2]),
                      I1=pol(K[d1]), I2=pol(K[d2]))
        _, fam['luvared'] = s.importar('cat', ids[0],
                                       item_base('LUVA DE REDUÇÃO', 'LUVA RED', d1, d2, {'ContentGeometryParamDefinition': geo, **kg(P_LUVA_RED[(d1, d2)])}),
                                       {'*': porta_thd(d1), 'S2': porta_thd(d2)}, familia=fam.get('luvared'))
        n += 1
    log.append(f'luva de redução TUPY: {n} combinações')

    # 7) UNIÃO assento cônico de ferro (fig. 340): pilha de 3 cilindros com o comprimento total A; porca = S
    for nd in DN:
        ids = cat_ids(s, 'UNION, 3000 LB, FPT, MSS-SP-83', nd) or cat_ids(s, 'UNION, 3000 LB, FPT, MSS-SP-83', 3.0)
        A, S = UNIAO[nd]
        ext = A * 0.25
        geo = geo_set(geo_cat(s, ids[0]), D1=pol(S * 0.75), D3=pol(S * 0.75), L1=pol(ext), L3=pol(ext), L2=pol(A - 2 * ext),
                      D2=pol(S), I1=pol(K[nd]), I2=pol(K[nd]))
        _, fam['uniao'] = s.importar('cat', ids[0], item_base('UNIÃO ASSENTO CÔNICO DE FERRO', 'UNIAO', nd, extra={
            'ContentGeometryParamDefinition': geo, 'NominalDiameter': nd, 'MatchingPipeOd': OD_PLANT[nd], **kg(P_UNIAO[nd]),
            'PartSizeLongDesc': f'UNIÃO ASSENTO CÔNICO DE FERRO; DN {TXT[nd]}; {NORMA_TUPY}'}),
            {'*': porta_thd(nd)}, familia=fam.get('uniao'))
    log.append(f'união TUPY 340: {len(DN)} DN')

    # 8) BUCHA DE REDUÇÃO (fig. 241): macho (d1) x fêmea (d2); rosca macho = K(d1), sextavado = A - K(d1)
    n = 0
    for (d1, d2), (A, S) in BUCHA.items():
        ids = cat_ids(s, 'HEX HEAD BUSHING, MPTXFPT, ASME B16.11', d1, s2=d2)
        if not ids:
            base = cat_ids(s, 'HEX HEAD BUSHING, MPTXFPT, ASME B16.11', d1)
            if not base:
                falta.append(f'bucha {nd_txt(d1, d2)}')
                continue
            ids = base[-1:]
        geo = geo_set(geo_cat(s, ids[0]), L1=pol(K[d1]), L2=pol(A - K[d1]), D2=pol(S), I2=pol(K[d2]))
        _, fam['bucha'] = s.importar('cat', ids[0],
                                     item_base('BUCHA DE REDUÇÃO', 'BUCHA RED', d1, d2, {'ContentGeometryParamDefinition': geo, **kg(P_BUCHA[(d1, d2)])}),
                                     {'S1': porta_thd(d1, 'THDM'), 'S2': porta_thd(d2)}, familia=fam.get('bucha'))
        n += 1
    log.append(f'bucha de redução TUPY 241: {n} combinações')

    # 9) NIPLE DUPLO (fig. 280): roscas macho K nas pontas, sextavado no meio (classe Nipple do catálogo)
    for nd in DN:
        ids = cat_ids(s, 'NIPPLE, MPT, ASME B36.11', nd)
        H, S = NIPLE[nd]
        geo = geo_set(geo_cat(s, ids[0]), L1=pol(K[nd]), L3=pol(K[nd]), L2=pol(H - 2 * K[nd]), D2=pol(S))
        _, fam['niple'] = s.importar('cat', ids[0], item_base('NIPLE DUPLO', 'NIPLE DUPLO', nd, extra={'ContentGeometryParamDefinition': geo, **kg(P_NIPLE[nd])}),
                                     {'*': porta_thd(nd, 'THDM')}, familia=fam.get('niple'))
    log.append(f'niple duplo TUPY 280: {len(DN)} DN')

    # 10) TAMPÃO (fig. 301) e BUJÃO (fig. 291, cabeça quadrada)
    for nd in DN:
        o = cat_ids(s, 'CAP, 150 LB, FPT, ASME B16.3', nd)[0]
        geo = geo_set(geo_cat(s, o), L=pol(TAMPAO[nd]), I=pol(K[nd]))
        _, fam['tampao'] = s.importar('cat', o, item_base('TAMPÃO', 'TAMPAO', nd, extra={'ContentGeometryParamDefinition': geo, **kg(P_TAMPAO[nd])}),
                                      {'*': porta_thd(nd)}, familia=fam.get('tampao'))
        A, S = BUJAO[nd]
        ids = cat_ids(s, 'PLUG, SQUARE HEAD, MPT, ASME B16.11', nd) or cat_ids(s, 'PLUG, HEX HEAD, MPT, ASME B16.11', nd)
        if not ids:
            falta.append(f'bujão {TXT[nd]}')
            continue
        geo = geo_set(geo_cat(s, ids[0]), L1=pol(K[nd]), L2=pol(2.0), L3=pol(A - K[nd] - 2.0), D2=pol(S), D3=pol(S))
        _, fam['bujao'] = s.importar('cat', ids[0], item_base('BUJÃO', 'BUJAO', nd, extra={'ContentGeometryParamDefinition': geo, **kg(P_BUJAO[nd])}),
                                     {'*': porta_thd(nd, 'THDM')}, familia=fam.get('bujao'))
    log.append('tampão 301 e bujão 291 TUPY')

    # 11) VÁLVULA ESFERA TRIPARTIDA BSP (clone da esfera SW 300 da base, só os DN que a base tem)
    n = 0
    for nd in DN:
        o = s.q("select PnPID, ContentGeometryParamDefinition from main.EngineeringItems "
                "where PartFamilyLongDesc like 'Ball Valve, Full Bore, 300 LB, SW%' and NominalDiameter=?", (nd,))
        if not o:
            falta.append(f'válvula esfera tripartida {TXT[nd]} (sem medida: pedir catálogo do fornecedor)')
            continue
        o = o[0]
        cubo = pol(K[nd] + 2.0)
        kv = dict(L1=cubo, L2=cubo, I1=pol(K[nd]), I2=pol(K[nd]))
        if nd in VALV_ENTRE_PORTAS:
            kv['L'] = pol(VALV_ENTRE_PORTAS[nd])
        geo = geo_set(o[1], **kv)
        Lp = float(re.search(r'(^|,)L=([0-9.]+)', geo).group(2))
        d = (f'VÁLVULA; ESFERA; TRIPARTIDA; DN {TXT[nd]}; PASSAGEM PLENA; EXTREMIDADES ROSCADAS BSP; CORPO AÇO-CARBONO '
             f'ASTM A216 GR. WCB; ESFERA/HASTE AÇO INOX; SEDE PTFE; CLASSE 300; ACIONAMENTO MANUAL POR ALAVANCA; ASME B16.34.')
        _, fam['valv'] = s.importar('main', o[0], {
            'PartFamilyLongDesc': d.replace(f'DN {TXT[nd]}; ', ''), 'PartSizeLongDesc': d, 'ShortDescription': 'VALV ESFERA TRIP',
            'ItemCode': item_code('VALV ESFERA TRIP', nd), 'MaterialCode': 'ASTM A216 WCB', 'CompatibleStandard': 'ASME B16.34',
            'ContentGeometryParamDefinition': geo, 'ContentIsoSymbolDefinition': 'TYPE=VALVE,SKEY=VBSC',
            **(kg(P_VALV[nd]) if nd in P_VALV else {})},
            {'*': {'EndType': 'THDF', 'EngagementLength': pol(K[nd])}}, {'Valve': {'Length': Lp}}, familia=fam.get('valv'))
        n += 1
    log.append(f'válvula esfera tripartida BSP: {n} DN')

    # 12) remove todas as peças da base (solda) e confere
    apagadas = s.apagar_base()
    log.append(f'{apagadas} peças da spec base (solda BW/SW) removidas')
    s.con.commit()
    sobra = s.q("select count(*) from main.EngineeringItems where ItemCode not like ? or ItemCode is null", (PREFIXO + '-%',))[0][0]
    orfas = s.q("select count(*) from main.PartPort where Part not in (select PnPID from main.EngineeringItems)")[0][0]
    total = s.q("select count(*) from main.EngineeringItems")[0][0]
    s.cur.execute("detach database cat")
    ok = s.q("pragma integrity_check")[0][0]
    s.con.execute('vacuum')
    s.con.close()
    log.append(f'spec final: {total} peças | fora do padrão: {sobra} | portas órfãs: {orfas} | integridade: {ok}')
    if sobra or orfas or ok != 'ok':
        raise SystemExit('\n'.join(log) + '\nFALHOU a conferência da spec')

    # 13) pacote .pspx: tabela de derivação só com TÊ (T) e TÊ DE REDUÇÃO (R) TUPY
    with zipfile.ZipFile(os.path.join(BASE_DIR, BASE + '.pspx')) as zin, zipfile.ZipFile(pspx, 'w') as zout:
        for info in zin.infolist():
            data = zin.read(info.filename)
            if info.filename == '_rels/.rels':
                data = data.replace(f'Target="{BASE}.pspc"'.encode(), f'Target="{NOME}.pspc"'.encode())
            elif info.filename == 'content/branchtable.xml':
                data = tabela_derivacao(data.decode('utf-8-sig'), fam, log)
            zout.writestr(info, data, compress_type=info.compress_type)
    print('\n'.join(log))
    if falta:
        print('NÃO INCLUÍDO:\n  ' + '\n  '.join(falta))
    print('OK', pspx)


def tabela_derivacao(txt, fam, log):
    root = ET.fromstring(txt)
    simbs = root.find('BranchSymbols')
    modelo = copy.deepcopy(simbs[0])
    for x in list(simbs):
        simbs.remove(x)
    nomes = {'T': ('Tê TUPY 130', 'Tee', 'TÊ 90°; ' + NORMA_TUPY, fam['te']),
             'R': ('Tê de redução TUPY 130R', 'Tee', 'TÊ DE REDUÇÃO 90°; ' + NORMA_TUPY, fam['tered'])}
    for nome, (descr, tipo, famnome, famid) in nomes.items():
        b = copy.deepcopy(modelo)
        b.find('Name').text = nome
        b.find('Description').text = descr
        refs = b.find('BranchPartReferences')
        for r in list(refs)[1:]:
            refs.remove(r)
        pr = refs.find('.//PartReference')
        pr.set('PartType', tipo)
        pr.set('PartFamilyName', famnome)
        pr.set('PartFamilyId', str(uuid.UUID(bytes_le=famid)))
        simbs.append(b)
    itens = root.find('BranchTableItems') if root.find('BranchTableItems') is not None else None
    pai = itens if itens is not None else next(p for p in root.iter() if p.find('BranchTableItem') is not None)
    modelo_it = copy.deepcopy(pai.find('BranchTableItem'))
    for x in list(pai.findall('BranchTableItem')):
        pai.remove(x)
    n = 0
    for h in DN:
        for b in DN:
            if b > h:
                continue
            it = copy.deepcopy(modelo_it)
            it.find('Header').set('Value', f'{h:g}')
            it.find('Branch').set('Value', f'{b:g}')
            opts = it.find('BranchOptions')
            for x in list(opts):
                opts.remove(x)
            sym = ET.SubElement(opts, 'BranchSymbol')
            sym.text = 'T' if b == h or (h, b) not in TE_RED else 'R'
            pai.append(it)
            n += 1
    log.append(f'tabela de derivação: {n} células (T = tê 130; R = tê de redução 130R; demais reduções = T + bucha)')
    return ('<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(root, encoding='unicode')).encode('utf-8')


if __name__ == '__main__':
    main(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'specs'))
