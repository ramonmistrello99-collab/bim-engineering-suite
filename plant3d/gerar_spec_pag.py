# -*- coding: utf-8 -*-
"""
Gera a especificação de tubulação BIM Engineering Suite "PAG-AU150" para o AutoCAD Plant 3D 2027.

Base: spec PN01CB2S01 que vem com o Plant 3D (aço carbono classe 150):
      1" encaixe e solda (ASME B16.11 #3000) | 2" e 3" solda de topo (ASME B16.9 A234 WPB)
      sockolets 2"x1" e 3"x1", weldolet 3"x2", reduções 2x1 e 3x2.
Mudanças BIM Engineering Suite:
  - tubo 1" passa de SCH XS para SCH 40; 2" e 3" de "STD" para "SCH 40" (mesma parede)
  - conexões de solda de topo com "SCH 40" na descrição (compra correta)
  - derivação 3"x2" = weldolet (a base usava boca de lobo sem reforço)
  - peças novas: válvula esfera tripartida 1" rosca fêmea BSP e engate rápido camlock 1"
    (ERT-F rosca MACHO BSP + ERT-C espigão), rosqueado direto na válvula - sem niple (06/11/2026)
  - SÓ SOLDA DE TOPO (05/11/2026): tê de redução B16.9 3"x2" e 2"x1", curvas 1" raio longo 90/45 de topo;
    3"x1" = tê 3"x2" + redução 2"x1". Sockolets e peças SW continuam na spec (vêm da base), mas o modelo não usa.
  - descrições em português e código de item BIM Engineering Suite (ItemCode) em todas as peças usadas
Nunca altera os arquivos originais do Plant 3D: trabalha numa cópia na pasta de saída.

Uso:  python gerar_spec_pag.py <pasta_saida>
"""
import copy
import datetime
import os
import re
import shutil
import sqlite3
import unicodedata
import sys
import uuid
import xml.etree.ElementTree as ET
import zipfile

BASE_DIR = r"C:\AutoCAD Plant 3D 2027 Content\CPak ASME"
BASE = "PN01CB2S01"
NOME = "PAG-AU150"
DESCRICAO = ("BIM Engineering Suite - Agua de utilidades/limpeza - Aco carbono classe 150 - "
             "1in, 2in e 3in solda de topo SCH 40 (sem encaixe) - derivacao por te de reducao - rosca BSP nos pontos de uso")
MM = 1 / 25.4  # mm -> polegada (unidade interna da spec)


def ticks():
    # data fixa: a spec gerada é sempre igual byte a byte (mesmos GUIDs, mesma data)
    return int((datetime.datetime(2026, 11, 4) - datetime.datetime(1, 1, 1)).total_seconds() * 1e7)


_NS = uuid.UUID('6f1c2b1e-2f51-4a3e-9a63-5041c0a1d150')
_seq = [0]


def g():
    """GUID determinístico (mesma sequência de geração -> mesmos GUIDs)."""
    _seq[0] += 1
    return uuid.uuid5(_NS, f'{NOME}-{_seq[0]}').bytes_le


def tam(d):
    return {0.5: '1/2"', 0.75: '3/4"', 1.0: '1"', 1.5: '1.1/2"', 2.0: '2"', 3.0: '3"'}.get(d, f'{d:g}"')


class Spec:
    def __init__(self, caminho):
        # URI: permite anexar os catálogos do Plant SOMENTE LEITURA (?mode=ro) no passo 3e
        self.con = sqlite3.connect('file:/' + os.path.abspath(caminho).replace(os.sep, '/').replace(' ', '%20'), uri=True)
        self.cur = self.con.cursor()
        self.base_tables = dict(self.cur.execute("select TableName, BaseTable from PnPTables"))
        fisicas = {r[0] for r in self.cur.execute("select name from sqlite_master where type='table'")}
        self.fisicas = fisicas

    def q(self, s, a=()):
        return self.cur.execute(s, a).fetchall()

    def novo_id(self):
        self.cur.execute("insert into PnPSys_PnPBase_PnPID(d) values (null)")
        return self.cur.lastrowid

    def novo_rel(self):
        self.cur.execute("insert into PnPSys_RelationshipSystem_PnPID(d) values (null)")
        return self.cur.lastrowid

    def cadeia(self, classe):
        out = []
        c = classe
        while c and c not in ('EngineeringItems', 'PnPBase'):
            if c in self.fisicas:
                out.append(c)
            c = self.base_tables.get(c)
        return out

    def copiar_linha(self, tabela, pid_origem, pid_novo, alterar=None):
        cols = [r[1] for r in self.cur.execute(f"pragma table_info({tabela})")]
        row = self.cur.execute(f"select * from {tabela} where PnPID=?", (pid_origem,)).fetchone()
        if row is None:
            return
        d = dict(zip(cols, row))
        d['PnPID'] = pid_novo
        for k, v in (alterar or {}).items():
            if k in d:
                d[k] = v
        self.cur.execute(f"insert into {tabela} ({','.join(cols)}) values ({','.join('?' * len(cols))})",
                         [d[c] for c in cols])

    def clonar(self, origem, item, portas, classe_tab=None, familia=None):
        """Clona a peça 'origem' com alterações em EngineeringItems (item), na tabela da classe
        (classe_tab) e em cada porta extra (portas: dict por nome de porta)."""
        classe = self.q("select PnPClassName from PnPBase where PnPID=?", (origem,))[0][0]
        pid = self.novo_id()
        self.cur.execute("insert into PnPBase values (?,?,0,0,?,?)", (pid, classe, g(), ticks()))
        fam = familia or g()
        alt = dict(item)
        alt.update({'PartFamilyId': fam, 'CatalogPartFamilyId': fam, 'SizeRecordId': g()})
        self.copiar_linha('EngineeringItems', origem, pid, alt)
        for t in self.cadeia(classe):
            self.copiar_linha(t, origem, pid, (classe_tab or {}).get(t))
        for rel, _g, _ts, _part, porta, nome in self.q("select * from PartPort where Part=?", (origem,)):
            ppid = self.novo_id()
            self.cur.execute("insert into PnPBase values (?,?,0,0,?,?)", (ppid, 'Port', g(), ticks()))
            a = dict(portas.get(nome, {}))
            a['SizeRecordId'] = g()
            self.copiar_linha('Port', porta, ppid, a)
            nrel = self.novo_rel()
            self.cur.execute("insert into PartPort values (?,?,?,?,?,?)", (nrel, g(), ticks(), pid, ppid, nome))
            self.cur.execute("insert into PnPRowRelations values (?,?,?)", (pid, nrel, 'PartPort'))
            self.cur.execute("insert into PnPRowRelations values (?,?,?)", (ppid, nrel, 'PartPort'))
        return pid, fam

    def importar(self, banco, origem, item, portas=None, classe_tab=None, familia=None):
        """Como clonar, mas a peça vem de um catálogo anexado ('cat' tubos/conexões, 'val' válvulas). portas: '*' = todas;
        a porta S1 fica na própria linha de EngineeringItems (mesma lógica do gerar_spec_galv.py)."""
        classe = self.q(f"select PnPClassName from {banco}.PnPBase where PnPID=?", (origem,))[0][0]
        # classe sem tabela física na base (ex.: Strainer): cria a tabela com o mesmo esquema do catálogo, senão o Plant não
        # acha a peça ("Unknown part, centerline used" no PCF to Pipe, PRJ0001 01/12/2026)
        c = classe
        while c and c not in ('EngineeringItems', 'PnPBase'):
            if c not in self.fisicas:
                sql = self.cur.execute(f"select sql from {banco}.sqlite_master where type='table' and name=?", (c,)).fetchone()
                if sql:
                    self.cur.execute(sql[0])
                    self.fisicas.add(c)
            c = self.base_tables.get(c)
        pid = self.novo_id()
        self.cur.execute("insert into main.PnPBase values (?,?,0,0,?,?)", (pid, classe, g(), ticks()))
        fam = familia or g()
        alt = dict((portas or {}).get('*', {}))
        alt.update((portas or {}).get('S1', {}))
        alt.update(item)
        alt.update({'PartFamilyId': fam, 'CatalogPartFamilyId': fam, 'SizeRecordId': g()})

        def copiar(tabela, pid_o, pid_n, alterar):
            cols_dst = [r[1] for r in self.cur.execute(f"pragma main.table_info({tabela})")]
            cols_src = [r[1] for r in self.cur.execute(f"pragma {banco}.table_info({tabela})")]
            row = self.cur.execute(f"select * from {banco}.{tabela} where PnPID=?", (pid_o,)).fetchone() if cols_src else None
            if row is None:
                return
            d = dict(zip(cols_src, row))
            d['PnPID'] = pid_n
            d.update({k: v for k, v in (alterar or {}).items() if k in cols_dst})
            cols = [c for c in cols_dst if c in d]
            self.cur.execute(f"insert into main.{tabela} ({','.join(cols)}) values ({','.join('?' * len(cols))})", [d[c] for c in cols])
        copiar('EngineeringItems', origem, pid, alt)
        for t in self.cadeia(classe):
            copiar(t, origem, pid, (classe_tab or {}).get(t))
        for porta, nome in self.q(f"select Port, Name from {banco}.PartPort where Part=? order by Name", (origem,)):
            ppid = self.novo_id()
            self.cur.execute("insert into main.PnPBase values (?,?,0,0,?,?)", (ppid, 'Port', g(), ticks()))
            a = dict((portas or {}).get('*', {}))
            a.update((portas or {}).get(nome, {}))
            a['SizeRecordId'] = g()
            copiar('Port', porta, ppid, a)
            nrel = self.novo_rel()
            self.cur.execute("insert into main.PartPort values (?,?,?,?,?,?)", (nrel, g(), ticks(), pid, ppid, nome))
            self.cur.execute("insert into main.PnPRowRelations values (?,?,?)", (pid, nrel, 'PartPort'))
            self.cur.execute("insert into main.PnPRowRelations values (?,?,?)", (ppid, nrel, 'PartPort'))
        return pid, fam


def geo_set(geo, **kv):
    for k, v in kv.items():
        if re.search(rf'(^|,){k}=', geo):
            geo = re.sub(rf'(^|,){k}=[0-9.\-]+', rf'\g<1>{k}={v}', geo)
        else:
            geo += f',{k}={v}'
    return geo


def pol(mm):
    return round(mm / 25.4, 4)


# ---------------------------------------------------------------- descrições em português
def traduzir(fam, size, d1, d2):
    f = fam.upper()
    t = tam(d1) + (f' x {tam(d2)}' if d2 and d2 != d1 else '')
    regras = [
        (r'^PIPE, SEAMLESS', 'TUBO AÇO CARBONO SEM COSTURA ASTM A106 GR.B, SCH 40, PONTAS LISAS, ASME B36.10', 'TUBO'),
        (r'^ELL 90 LR, BW', 'CURVA 90 GRAUS RAIO LONGO, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'CURVA 90 RL'),
        (r'^ELL 45 LR, BW', 'CURVA 45 GRAUS RAIO LONGO, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'CURVA 45 RL'),
        (r'^ELL 90, 3000 LB, SW', 'CURVA 90 GRAUS, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'CURVA 90 SW'),
        (r'^ELL 45, 3000 LB, SW', 'CURVA 45 GRAUS, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'CURVA 45 SW'),
        (r'^TEE, BW', 'TÊ RETO, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'TÊ RETO'),
        (r'^TEE, 3000 LB, SW', 'TÊ RETO, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'TÊ SW'),
        (r'^TEE \(RED\), 3000 LB, SW', 'TÊ DE REDUÇÃO, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'TÊ RED SW'),
        (r'^REDUCER \(CONC\), BW', 'REDUÇÃO CONCÊNTRICA, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'RED CONC'),
        (r'^REDUCER \(ECC\), BW', 'REDUÇÃO EXCÊNTRICA, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'RED EXC'),
        (r'^SOCKOLET', 'SOCKOLET 3000#, SOLDA DE TOPO x ENCAIXE (SW), ASTM A105, MSS SP-97', 'SOCKOLET'),
        (r'^WELDOLET', 'WELDOLET STD, SOLDA DE TOPO, ASTM A105, MSS SP-97', 'WELDOLET'),
        (r'^CAP, BW', 'TAMPÃO, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9', 'TAMPÃO'),
        (r'^CAP, 3000 LB, SW', 'TAMPÃO, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'TAMPÃO SW'),
        (r'^COUPLING, 3000 LB, SW', 'LUVA, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, ASME B16.11', 'LUVA SW'),
        (r'^UNION, 3000 LB, SW', 'UNIÃO, ENCAIXE P/ SOLDA (SW) 3000#, ASTM A105, MSS SP-83', 'UNIÃO SW'),
    ]
    for pad, desc, curto in regras:
        if re.search(pad, f):
            return desc, f'{desc} - {t}', curto
    return None


def item_code(curto, d1, d2):
    a = f'{d1:g}'.replace('.', 'P')
    b = f'X{d2:g}'.replace('.', 'P') if d2 and d2 != d1 else ''
    # sem acento no código (TÊ -> TE, TAMPÃO -> TAMPAO): com acento virava PAG-T-RETO-3 / PAG-TAMP-O-2
    curto = unicodedata.normalize('NFKD', curto).encode('ascii', 'ignore').decode()
    return 'PAG-' + re.sub(r'[^A-Z0-9]+', '-', curto.upper()).strip('-') + f'-{a}{b}'


def main(saida):
    os.makedirs(saida, exist_ok=True)
    pspc = os.path.join(saida, NOME + '.pspc')
    pspx = os.path.join(saida, NOME + '.pspx')
    for f in (pspc, pspx):
        if os.path.exists(f):
            os.remove(f)
    shutil.copy2(os.path.join(BASE_DIR, BASE + '.pspc'), pspc)
    s = Spec(pspc)
    log = []

    s.cur.execute("update RepositoryDescriptor set Name=?, RepositoryID=?, Description=?",
                  (NOME, '{' + str(uuid.uuid5(_NS, NOME + '-repo')) + '}', DESCRICAO))
    # identidade própria: o Plant 3D ignora uma spec com o mesmo DBID/GUIDs de outra do projeto
    s.cur.execute("update PnPDatabase set DBID=?", (g(),))
    for (pid,) in s.q("select PnPID from PnPBase where PnPID<>1"):
        s.cur.execute("update PnPBase set PnPGuid=? where PnPID=?", (g(), pid))
    for (rid,) in s.q("select PnPID from PartPort"):
        s.cur.execute("update PartPort set PnPGuid=? where PnPID=?", (g(), rid))
    log.append('DBID e GUIDs novos (spec independente da PN01CB2S01)')

    # 1) tubo 1" SCH 40 e 2"/3" SCH 40 (STD tem a mesma parede até 10")
    #    (01/12/2026, PRJ0001 selagem: também 3/4" e 1.1/2" - só UPDATE nas linhas da base, nenhum identificador novo)
    for pid, nd in s.q("select PnPID, NominalDiameter from EngineeringItems where PartCategory='Pipe' and NominalDiameter in (0.75,1,1.5,2,3)"):
        s.cur.execute("update EngineeringItems set Schedule='40' where PnPID=?", (pid,))
        s.cur.execute("update Port set Schedule='40' where PnPID in (select Port from PartPort where Part=?)", (pid,))
        s.cur.execute("update Pipe set LinearWeight=?, LinearWeightUnit='LB/FT' where PnPID=?",
                      ({0.75: 1.13, 1.0: 1.68, 1.5: 2.72, 2.0: 3.65, 3.0: 7.58}[nd], pid))
        log.append(f'tubo {tam(nd)} -> SCH 40')

    # 2) descrições em português + ItemCode nas peças de 1", 2" e 3"
    linhas = s.q("""select e.PnPID, e.PartFamilyLongDesc, e.NominalDiameter,
                     (select max(pt.NominalDiameter) from PartPort pp join Port pt on pt.PnPID=pp.Port
                       where pp.Part=e.PnPID and pt.NominalDiameter < e.NominalDiameter)
                    from EngineeringItems e where e.NominalDiameter in (0.75,1,1.5,2,3)""")
    n = 0
    for pid, fam, d1, d2 in linhas:
        tr = traduzir(fam or '', None, d1, d2)
        if not tr:
            continue
        fdesc, sdesc, curto = tr
        s.cur.execute("update EngineeringItems set PartFamilyLongDesc=?, PartSizeLongDesc=?, ShortDescription=?, ItemCode=? where PnPID=?",
                      (fdesc, sdesc, curto, item_code(curto, d1, d2), pid))
        n += 1
    log.append(f'{n} pecas traduzidas para portugues com codigo PAG')

    # 3) peças novas
    # 3a) válvula esfera tripartida 1" rosca fêmea BSP (clone da esfera SW 1")
    v_orig = s.q("select PnPID, ContentGeometryParamDefinition from EngineeringItems where PartFamilyLongDesc like 'Ball Valve, Full Bore, 300 LB, SW%' and NominalDiameter=1")[0]
    # L = distância entre as portas (fundo da rosca); comprimento total = L + L1 + L2 = 3,51" (89 mm)
    # medidas em polegada "redondas": o PCF usa o mesmo valor x 25,4 sem arredondar (o Plant exige casar exato)
    L = 2.0
    geo = v_orig[1]
    geo = re.sub(r'(^|,)L=[0-9.]+', rf'\1L={L:.4f}', geo)
    for k, v in (('L1', 0.7563), ('L2', 0.7563), ('I1', 0.6875), ('I2', 0.6875)):
        geo = re.sub(rf'(^|,){k}=[0-9.\-]+', rf'\1{k}={v:.4f}', geo)
    desc_v = ('VÁLVULA ESFERA TRIPARTIDA, PASSAGEM PLENA, 300 LBS, CORPO AÇO CARBONO ASTM A216 WCB, '
              'ESFERA AISI 316, SEDE RPTFE, EXTREMIDADES ROSCA FÊMEA BSP, ACIONAMENTO POR ALAVANCA')
    s.clonar(v_orig[0],
             {'PartFamilyLongDesc': desc_v, 'PartSizeLongDesc': desc_v + ' - 1"', 'ShortDescription': 'VÁLV ESFERA TRIP',
              'ItemCode': 'PAG-VESF-TRIP-BSP-1', 'EndType': 'THDF', 'EngagementLength': 0.6875, 'MaterialCode': 'ASTM A216 WCB',
              'CompatibleStandard': 'ASME B16.34', 'ContentGeometryParamDefinition': geo,
              'ContentIsoSymbolDefinition': 'TYPE=VALVE,SKEY=VBSC', 'Weight': 2.2},
             {'S2': {'EndType': 'THDF', 'EngagementLength': 0.6875}},
             {'Valve': {'Length': L}})
    log.append('nova: valvula esfera tripartida 1" BSP (89 mm face a face)')

    # 3b) engate rápido camlock 1" ADAPTADOR TIPO F (ERT-F, rosca MACHO BSP) + acoplador tipo C (ERT-C, espigão),
    #     rosqueado DIRETO na válvula (rosca fêmea): sem niple duplo (pedido do usuário 06/11/2026 - o tipo A, rosca
    #     fêmea, obrigava um niple macho-macho entre a válvula e o engate). Clone da luva FPT 1" (classe Coupling).
    #     Medida da face da válvula à ponta do espigão: 4" (102 mm; F ~2,25" com ~0,75" de rosca dentro da válvula
    #     + C ~3,5" encaixado ~1" no adaptador) - confirmar no catálogo do fornecedor (varia ~10 mm).
    #     Modelado simétrico (rosca macho nas duas pontas, como era o niple, que ligava certo na válvula): o PCF to
    #     Pipe escolhe sozinho qual ponta encosta na válvula, e com pontas diferentes a ligação falhava.
    c_orig = s.q("select PnPID from EngineeringItems where PartFamilyLongDesc like 'COUPLING, 3000 LB, FPT%' and NominalDiameter=1")[0][0]
    # niple duplo: FORA DE USO desde 06/11/2026, mas continua clonado AQUI, na mesma posição: os GUIDs e PnPIDs da
    # spec saem de uma sequência (g(), novo_id()); tirar esta peça deslocava os identificadores de todas as
    # seguintes (o tê de redução 3"x2" herdou o identificador de família do camlock A) e o Plant, com o modelo já
    # feito na spec anterior, pôs 23 reduções "PH IMPERIAL" 3"x1" entre tê e tubo no PCF to Pipe (ensaiado 06/11/2026).
    Ln = 2.0
    desc_n = 'NIPLE DUPLO, AÇO CARBONO ASTM A106 GR.B, SCH 80, ROSCA MACHO BSP NAS DUAS EXTREMIDADES, L=51 MM (2")'
    s.clonar(c_orig,
             {'PartFamilyLongDesc': desc_n, 'PartSizeLongDesc': desc_n + ' - 1"', 'ShortDescription': 'NIPLE DUPLO',
              'ItemCode': 'PAG-NIPLE-DUPLO-BSP-1', 'EndType': 'THDM', 'EngagementLength': 0.0, 'MaterialCode': 'ASTM A106 GR.B',
              'CompatibleStandard': 'ASME B36.10', 'PressureClass': None, 'Schedule': '80',
              'ContentGeometryParamDefinition': f'D=1.315,L={Ln:.4f},OF=-1,L1=0,I1=0,L2=0,I2=0',
              'ContentIsoSymbolDefinition': 'TYPE=COUPLING,SKEY=NRSC', 'Weight': 0.25},
             {'S2': {'EndType': 'THDM', 'EngagementLength': 0.0, 'PressureClass': None, 'Schedule': '80'}},
             {'Coupling': {'Length': Ln}})
    log.append('niple duplo 1" mantido na spec SEM USO (so para nao deslocar os identificadores)')
    Lc = 4.0
    desc_c = ('ENGATE RÁPIDO TIPO CAMLOCK, ALUMÍNIO, 150 PSI, ADAPTADOR TIPO F (ERT-F) ROSCA MACHO BSP '
              '+ ACOPLADOR TIPO C (ERT-C) COM ESPIGÃO P/ MANGUEIRA')
    pid_c, _ = s.clonar(c_orig,
             {'PartFamilyLongDesc': desc_c, 'PartSizeLongDesc': desc_c + ' - 1"', 'ShortDescription': 'ENGATE CAMLOCK',
              'ItemCode': 'PAG-CAMLOCK-F-C-1', 'EndType': 'THDM', 'EngagementLength': 0.0, 'Material': 'AL',
              'MaterialCode': 'ALUMINIO', 'CompatibleStandard': 'MIL-C-27487', 'PressureClass': '150',
              'ContentGeometryParamDefinition': f'D=1.9,L={Lc:.4f},OF=-1,L1=0,I1=0,L2=0,I2=0',
              'ContentIsoSymbolDefinition': 'TYPE=UNION,SKEY=UNSC', 'Weight': 0.7},
             {'S2': {'EndType': 'THDM', 'EngagementLength': 0.0, 'PressureClass': '150'}},
             {'Coupling': {'Length': Lc}})
    # o camlock F ocupa a posição do antigo camlock A na sequência (identificadores das peças seguintes inalterados),
    # mas ganha GUIDs próprios: com os do tipo A o Plant poderia tratá-lo como a peça antiga (rosca fêmea)
    reid = lambda: uuid.uuid5(_NS, f'{NOME}-camlockF-{next(_cf)}').bytes_le
    _cf = iter(range(1, 100))
    fam_c = reid()
    s.cur.execute("update PnPBase set PnPGuid=? where PnPID=?", (reid(), pid_c))
    s.cur.execute("update EngineeringItems set PartFamilyId=?, CatalogPartFamilyId=?, SizeRecordId=? where PnPID=?",
                  (fam_c, fam_c, reid(), pid_c))
    for rel, porta in s.q("select PnPID, Port from PartPort where Part=?", (pid_c,)):
        s.cur.execute("update PartPort set PnPGuid=? where PnPID=?", (reid(), rel))
        s.cur.execute("update PnPBase set PnPGuid=? where PnPID=?", (reid(), porta))
        s.cur.execute("update Port set SizeRecordId=? where PnPID=?", (reid(), porta))
    log.append('nova: engate camlock 1" ERT-F BSP macho + ERT-C (102 mm da face da valvula, simetrico) - sem niple')

    # 3d) SÓ SOLDA DE TOPO (pedido do usuário 05/11/2026: "nada de encaixe"; derivação por tê de redução)
    #     tê de redução B16.9 (clone do tê reto): 3"x2" (C = 3,38", M = 3,25") e 2"x1" (C = 2,5", M = 2,0").
    #     3"x1" = tê 3"x2" + redução concêntrica 2"x1" (tê 3"x1" não é padrão da B16.9).
    desc_tr = 'TÊ DE REDUÇÃO, SOLDA DE TOPO, ASTM A234 WPB, SCH 40, ASME B16.9'
    fam_tr = None   # os dois tamanhos na mesma família (Spec Editor e tabela de derivação)
    for orig_d, d1, d2, od1, od2, C, M, peso in ((3.0, 3.0, 2.0, 3.5, 2.375, 3.38, 3.25, 7.1),
                                                 (2.0, 2.0, 1.0, 2.375, 1.315, 2.5, 2.0, 3.1)):
        t_orig = s.q("select PnPID from EngineeringItems where PartFamilyLongDesc like 'TÊ RETO, SOLDA DE TOPO%' and NominalDiameter=?", (orig_d,))[0][0]
        _, fam_tr = s.clonar(t_orig,
                 {'PartFamilyLongDesc': desc_tr, 'PartSizeLongDesc': f'{desc_tr} - {tam(d1)} x {tam(d2)}', 'ShortDescription': 'TÊ RED',
                  'ItemCode': item_code('TE RED', d1, d2), 'Weight': peso,
                  'ContentGeometryParamDefinition': f'D1={od1},D2={od1},D3={od2},L1={C},L2={C},L3={M},A=90,OF=-1'},
                 {'S3': {'NominalDiameter': d2, 'MatchingPipeOd': od2}}, familia=fam_tr)
        log.append(f'nova: tê de redução BW {tam(d1)} x {tam(d2)} ({item_code("TE RED", d1, d2)})')
    #     curvas 1" raio longo de solda de topo B16.9 (clone da curva RL 2"): 90 graus R = 1,5" (A = 38 mm);
    #     45 graus: centro-face B = 7/8" (22 mm) -> R = B / tan(22,5) = 2,1124" (como a base faz no 2" e 3")
    for ang_c, rot, peso, R in ((90, 'CURVA 90 RL', 0.35, 1.5), (45, 'CURVA 45 RL', 0.2, 2.1124)):
        c2 = s.q("select PnPID, PartFamilyLongDesc, PartFamilyId from EngineeringItems where ItemCode=?", (item_code(rot, 2.0, None),))[0]
        s.clonar(c2[0],
                 {'PartSizeLongDesc': f'{c2[1]} - 1"', 'ItemCode': item_code(rot, 1.0, None), 'NominalDiameter': 1.0,
                  'MatchingPipeOd': 1.315, 'Weight': peso,
                  'ContentGeometryParamDefinition': f'D=1.315,D2=0,R={R},A={ang_c},OF=-1'},
                 {'S2': {'NominalDiameter': 1.0, 'MatchingPipeOd': 1.315}},
                 {'Elbow': {'CurveRadius': R}}, familia=c2[2])   # mesma família das curvas 2" e 3"
        log.append(f'nova: curva {ang_c} RL BW 1" ({item_code(rot, 1.0, None)})')

    # 3e) PRJ0001 ÁGUA DE SELAGEM (01/12/2026). SEMPRE DEPOIS das peças acima: os identificadores saem de uma sequência e
    #     as peças antigas (usadas no PRJ0001) não podem mudar. Coletor 1.1/2" e distribuição 3/4" em solda de topo;
    #     rosca BSP só nos conjuntos de saída do manifold (dono: "somente na parte que precisa"), tubo aço carbono
    #     roscado, conexões de ferro maleável PRETO. Medidas entre portas (fundo da rosca) = famílias do Revit do modelo.
    cats = r"C:\AutoCAD Plant 3D 2027 Content\CPak ASME"
    for apelido, arq in (('cat', 'ASME Pipes and Fittings Catalog.pcat'), ('val', 'ASME Valves Catalog.pcat')):
        s.cur.execute(f"attach database ? as {apelido}",
                      ('file:/' + os.path.join(cats, arq).replace(os.sep, '/').replace(' ', '%20') + '?mode=ro',))
    OD = {0.375: 0.675, 0.5: 0.84, 0.75: 1.05, 1.5: 1.9, 2.0: 2.375}
    K = {0.375: 10.1, 0.5: 13.2, 0.75: 14.5, 1.5: 19.1}          # rosca útil BSP (mm), como na PAG-GALV-BSP
    MI = ('FERRO MALEÁVEL PRETO (SEM GALVANIZAR); ROSCA BSP (ABNT NBR NM ISO 7-1); ABNT NBR 6943 / ISO 49')

    def thd(nd, tipo='THDF'):
        return {'EndType': tipo, 'EngagementLength': pol(K[nd]) if tipo == 'THDF' else 0.0, 'PressureClass': None,
                'NominalDiameter': nd, 'MatchingPipeOd': OD[nd]}

    def um(banco, desc, nd, nd2=None):
        r = s.q(f"select PnPID, ContentGeometryParamDefinition from {banco}.EngineeringItems where PartFamilyLongDesc like ? "
                f"and NominalDiameter=? order by PnPID", (desc + '%', nd))
        if nd2 is not None:
            r = [x for x in r if s.q(f"select 1 from {banco}.PartPort pp join {banco}.Port p on p.PnPID=pp.Port "
                                     f"where pp.Part=? and pp.Name='S2' and p.NominalDiameter=?", (x[0], nd2))]
        if not r:
            raise SystemExit(f'peça base não encontrada: {desc} {nd} {nd2}')
        return r[0]

    def texto(desc, d1, d2=None):
        return {'PartFamilyLongDesc': desc, 'PartSizeLongDesc': f'{desc} - {tam(d1)}' + (f' x {tam(d2)}' if d2 else '')}

    # curvas RL BW 3/4" e 1.1/2" (clone da curva 2", mesma família): 90 R = 1,5D; 45 R = B / tan 22,5 (B16.9 B = 7/16" e 1.1/8")
    for rot, ang_c, tabela in (('CURVA 90 RL', 90, {0.75: (1.125, 0.09), 1.5: (2.25, 0.45)}),
                               ('CURVA 45 RL', 45, {0.75: (1.0562, 0.05), 1.5: (2.716, 0.23)})):
        c2 = s.q("select PnPID, PartFamilyLongDesc, PartFamilyId from EngineeringItems where ItemCode=?", (item_code(rot, 2.0, None),))[0]
        for nd, (R, peso) in tabela.items():
            s.clonar(c2[0], {'PartSizeLongDesc': f'{c2[1]} - {tam(nd)}', 'ItemCode': item_code(rot, nd, None), 'NominalDiameter': nd,
                             'MatchingPipeOd': OD[nd], 'Weight': peso,
                             'ContentGeometryParamDefinition': f'D={OD[nd]},D2=0,R={R},A={ang_c},OF=-1'},
                     {'S2': {'NominalDiameter': nd, 'MatchingPipeOd': OD[nd]}}, {'Elbow': {'CurveRadius': R}}, familia=c2[2])
            log.append(f'nova: curva {ang_c} RL BW {tam(nd)} ({item_code(rot, nd, None)})')
    # tê reto BW 3/4" (C = 1.1/8") e 1.1/2" (C = 2.1/4")
    t2 = s.q("select PnPID, PartFamilyLongDesc, PartFamilyId from EngineeringItems where ItemCode=?", (item_code('TÊ RETO', 2.0, None),))[0]
    for nd, C, peso in ((0.75, 1.125, 0.2), (1.5, 2.25, 0.85)):
        s.clonar(t2[0], {'PartSizeLongDesc': f'{t2[1]} - {tam(nd)}', 'ItemCode': item_code('TÊ RETO', nd, None), 'NominalDiameter': nd,
                         'MatchingPipeOd': OD[nd], 'Weight': peso,
                         'ContentGeometryParamDefinition': f'D1={OD[nd]},D2={OD[nd]},D3={OD[nd]},L1={C},L2={C},L3={C},A=90,OF=-1'},
                 {p: {'NominalDiameter': nd, 'MatchingPipeOd': OD[nd]} for p in ('S2', 'S3')}, familia=t2[2])
        log.append(f'nova: tê reto BW {tam(nd)} ({item_code("TÊ RETO", nd, None)})')
    # redução concêntrica BW 1.1/2" x 3/4" (H = 2,5")
    r2 = s.q("select PnPID, PartFamilyLongDesc, PartFamilyId from EngineeringItems where ItemCode=?", (item_code('RED CONC', 2.0, 1.0),))[0]
    s.clonar(r2[0], {'PartSizeLongDesc': f'{r2[1]} - {tam(1.5)} x {tam(0.75)}', 'ItemCode': item_code('RED CONC', 1.5, 0.75),
                     'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'Weight': 0.28,
                     'ContentGeometryParamDefinition': f'D1={OD[1.5]},D2={OD[0.75]},L=2.5,OF=-1'},
             {'S2': {'NominalDiameter': 0.75, 'MatchingPipeOd': OD[0.75]}}, familia=r2[2])
    log.append(f'nova: redução concêntrica BW 1.1/2" x 3/4" ({item_code("RED CONC", 1.5, 0.75)})')
    # flange de pescoço (WN) 150 RF 1.1/2" (clone do WN 2" da base; medidas B16.5 do catálogo do Plant)
    f2 = s.q("select PnPID from EngineeringItems where PartFamilyLongDesc like 'FLANGE WN, 150 LB, RF%' and NominalDiameter=2")[0][0]
    desc_f = 'FLANGE DE PESCOÇO (WN), 150 LBS, FACE COM RESSALTO (RF), ASTM A105, SCH 40, ASME B16.5'
    s.clonar(f2, {**texto(desc_f, 1.5), 'ShortDescription': 'FLANGE WN', 'ItemCode': item_code('FLANGE WN', 1.5, None),
                  'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'Weight': 1.4,
                  'ContentGeometryParamDefinition': 'L=2.44,B=0.68,D1=5,D2=1.9,D3=2.56'},
             {'S2': {'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'Schedule': '40'}}, {'Flange': {'Length': 2.44}})
    log.append(f'nova: flange WN 150 RF 1.1/2" ({item_code("FLANGE WN", 1.5, None)})')
    # válvula borboleta wafer DN40 (V6001 do Revit: 33 mm face a face). Válvulas do catálogo de válvulas são da classe
    # ValveBody, que a spec não tem: clona a borboleta LUG 3" da base (classe Valve) com as medidas da WFR 1.1/2" do catálogo
    o = s.q("select PnPID from EngineeringItems where PartFamilyLongDesc like 'Butterfly Valve, 150 LB, LUG%' and NominalDiameter=3")[0][0]
    Lb = pol(33.0)
    desc_b = ('VÁLVULA BORBOLETA TIPO WAFER, 150 LBS, CORPO FERRO FUNDIDO, DISCO INOX, SEDE EPDM, '
              'ACIONAMENTO POR ALAVANCA, MONTAGEM ENTRE FLANGES ASME B16.5 150 RF')
    s.clonar(o, {**texto(desc_b, 1.5), 'ShortDescription': 'VÁLV BORBOLETA', 'ItemCode': item_code('VALV BORBOLETA', 1.5, None),
                 'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'EndType': 'WF', 'Material': 'CI', 'MaterialCode': 'FERRO FUNDIDO',
                 'Weight': 1.6, 'ContentGeometryParamDefinition':
                     f'B1=0.68,B2=0.68,D1=1.9,D2=1.9,H11=5,H12=5,H21=4.5,H22=4.5,L={Lb},LS=0,OF=-1,W1=0,W2=0,HA=4.5,DA=4'},
             {'S2': {'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'EndType': 'WF'}}, {'Valve': {'Length': Lb}})
    log.append(f'nova: válvula borboleta wafer DN40 ({item_code("VALV BORBOLETA", 1.5, None)})')
    # válvulas esfera tripartidas BSP 3/4" (40 mm) e 1.1/2" (122 mm) entre portas, como a de 1" (3a)
    desc_v2 = ('VÁLVULA ESFERA TRIPARTIDA, PASSAGEM PLENA, 300 LBS, CORPO AÇO CARBONO ASTM A216 WCB, '
               'ESFERA AISI 316, SEDE RPTFE, EXTREMIDADES ROSCA FÊMEA BSP, ACIONAMENTO POR ALAVANCA')
    for nd, Lmm, peso in ((0.75, 40.0, 0.61), (1.5, 122.0, 2.04)):
        o = s.q("select PnPID, ContentGeometryParamDefinition from EngineeringItems "
                "where PartFamilyLongDesc like 'Ball Valve, Full Bore, 300 LB, SW%' and NominalDiameter=?", (nd,))[0]
        geo = geo_set(o[1], L=pol(Lmm), L1=pol(K[nd] + 2), L2=pol(K[nd] + 2), I1=pol(K[nd]), I2=pol(K[nd]))
        s.clonar(o[0], {**texto(desc_v2, nd), 'ShortDescription': 'VÁLV ESFERA TRIP', 'ItemCode': item_code('VESF TRIP BSP', nd, None),
                        'EndType': 'THDF', 'EngagementLength': pol(K[nd]), 'MaterialCode': 'ASTM A216 WCB',
                        'CompatibleStandard': 'ASME B16.34', 'ContentGeometryParamDefinition': geo,
                        'ContentIsoSymbolDefinition': 'TYPE=VALVE,SKEY=VBSC', 'Weight': peso},
                 {'S2': {'EndType': 'THDF', 'EngagementLength': pol(K[nd])}}, {'Valve': {'Length': pol(Lmm)}})
        log.append(f'nova: válvula esfera tripartida BSP {tam(nd)} ({item_code("VESF TRIP BSP", nd, None)})')

    def mi(desc, curto, d1, d2=None, extra=None):
        d = {**texto(f'{desc}; {MI}', d1, d2), 'ShortDescription': curto, 'ItemCode': item_code(curto, d1, d2),
             'Material': 'MI', 'MaterialCode': 'FERRO MALEAVEL PRETO', 'CompatibleStandard': 'ABNT NBR 6943', 'PressureClass': None}
        d.update(extra or {})
        return d
    # união 3/4" assento cônico (Revit GF 332: 32 mm entre portas)
    o = um('cat', 'UNION, 3000 LB, FPT, MSS-SP-83', 0.75)
    geo = geo_set(o[1], D1=pol(37.5), D3=pol(37.5), D2=pol(50.0), L1=pol(15.25), L3=pol(15.25), L2=pol(30.5), I1=pol(K[0.75]), I2=pol(K[0.75]))
    s.importar('cat', o[0], mi('UNIÃO ASSENTO CÔNICO', 'UNIAO BSP', 0.75, extra={'ContentGeometryParamDefinition': geo, 'Weight': 0.27}),
               {'*': thd(0.75)})
    # tê de redução 3/4" x 1/2" (Revit GF 130: 15 mm tronco, 18 mm derivação, centro-porta)
    o = um('cat', 'TEE (RED), 150 LB, FPT, ASME B16.3', 0.75)
    geo = geo_set(o[1], D3=OD[0.5], L1=pol(15.0), L2=pol(15.0), L3=pol(18.0), I1=pol(K[0.75]), I2=pol(K[0.75]), I3=pol(K[0.5]))
    s.importar('cat', o[0], mi('TÊ DE REDUÇÃO 90°', 'TE RED BSP', 0.75, 0.5, {'ContentGeometryParamDefinition': geo, 'Weight': 0.18}),
               {'*': thd(0.75), 'S3': thd(0.5)})
    # luva de redução 3/4" x 3/8" (Revit GF 240: 14 mm entre portas); a ponta de 3/8" vai para a selagem da bomba
    o = um('cat', 'COUPLING, REDUCING, 150 LB, FPT, ASME B16.3', 0.75, 0.375)
    geo = geo_set(o[1], L=pol(14.0), L1=pol(K[0.75]), L2=pol(K[0.375]), I1=pol(K[0.75]), I2=pol(K[0.375]))
    s.importar('cat', o[0], mi('LUVA DE REDUÇÃO', 'LUVA RED BSP', 0.75, 0.375, {'ContentGeometryParamDefinition': geo, 'Weight': 0.09}),
               {'*': thd(0.75), 'S2': thd(0.375)})
    # filtro Y 3/4" BSP (Revit: 44,2 mm entre portas) e válvula de retenção 3/4" BSP (Revit: 66 mm)
    o = um('cat', 'Y-Type Strainer, FPT, 300 LB', 0.75)
    Lf = pol(44.2)
    desc_y = 'FILTRO Y, CORPO BRONZE/LATÃO, TELA INOX, EXTREMIDADES ROSCA FÊMEA BSP, 200 PSI'
    pf, _ = s.importar('cat', o[0], {**texto(desc_y, 0.75), 'ShortDescription': 'FILTRO Y', 'ItemCode': item_code('FILTRO Y BSP', 0.75, None),
                                     'Material': 'BRZ', 'MaterialCode': 'BRONZE', 'PressureClass': None, 'Weight': 0.45,
                                     'ContentGeometryParamDefinition': geo_set(o[1], L=Lf, I1=pol(K[0.75]), I2=pol(K[0.75]))},
                       {'*': thd(0.75)}, {'Strainer': {'Length': Lf}})
    # classe Valve (corpo "Strainer"), não Strainer: o PCF To Pipe 2027 nunca acha peça da classe Strainer na spec
    # ("Part not found, custom part used" mesmo com tabela, DESCRIPTION e palavra-chave certas); como Valve, com o PCF
    # escrevendo VALVE + SKEY FISC, acha (ensaiado no PRJ0001 02/12/2026). O iso continua filtro (TYPE=FILTER,SKEY=FISC).
    s.cur.execute("update main.PnPBase set PnPClassName='Valve' where PnPID=?", (pf,))
    s.cur.execute("delete from main.Strainer where PnPID=?", (pf,))
    s.cur.execute("drop table main.Strainer")   # tabela vazia que a spec base não tem: o esquema fica igual ao da spec do PRJ0001
    s.fisicas.discard('Strainer')
    s.cur.execute("insert into main.Valve (PnPID, Length, ValveAlignment, ValveDetail, ValveBodyType, FlowDependent) "
                  "values (?, ?, 'Inline', 'Continuous', 'Strainer', 1)", (pf, Lf))
    # retenção: clone da retenção SW 3/4" da base (classe Valve, mesmo desenho CPVI011000_OFOF da FPT do catálogo)
    o = s.q("select PnPID, ContentGeometryParamDefinition from EngineeringItems where PartFamilyLongDesc like 'Check Valve, Lift%SW%' "
            "and NominalDiameter=0.75")[0]
    Lr = pol(66.0)
    desc_r = 'VÁLVULA DE RETENÇÃO HORIZONTAL TIPO PORTINHOLA, CORPO BRONZE, EXTREMIDADES ROSCA FÊMEA BSP, 200 PSI'
    s.clonar(o[0], {**texto(desc_r, 0.75), 'ShortDescription': 'VÁLV RETENÇÃO', 'ItemCode': item_code('VALV RETENCAO BSP', 0.75, None),
                    'Material': 'BRZ', 'MaterialCode': 'BRONZE', 'PressureClass': None, 'Weight': 0.35, **thd(0.75),
                    'ContentIsoSymbolDefinition': 'TYPE=VALVE,SKEY=CKSC',
                    'ContentGeometryParamDefinition': geo_set(o[1], L=Lr, L1=pol(K[0.75] + 2), L2=pol(K[0.75] + 2),
                                                              I1=pol(K[0.75]), I2=pol(K[0.75]))},
             {'S2': thd(0.75)}, {'Valve': {'Length': Lr}})
    log.append('novas (rosca BSP, conjuntos de selagem): união 3/4", tê red 3/4"x1/2", luva red 3/4"x3/8", filtro Y 3/4", retenção 3/4"')
    # tê lateral 45 graus BW 1.1/2" (descidas das bombas para o coletor): família do Revit = 59,8 mm do centro às 3 portas
    Llat = pol(59.8)
    desc_l = 'TÊ LATERAL 45 GRAUS, SOLDA DE TOPO, ASTM A234 WPB, SCH 40'
    s.clonar(t2[0], {**texto(desc_l, 1.5), 'ShortDescription': 'TÊ LATERAL 45', 'ItemCode': item_code('TE LAT45', 1.5, None),
                     'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5], 'Weight': 1.1,
                     'ContentGeometryParamDefinition': f'D1={OD[1.5]},D2={OD[1.5]},D3={OD[1.5]},L1={Llat},L2={Llat},L3={Llat},A=45,OF=-1'},
             {p: {'NominalDiameter': 1.5, 'MatchingPipeOd': OD[1.5]} for p in ('S2', 'S3')})
    log.append(f'nova: tê lateral 45 BW 1.1/2" ({item_code("TE LAT45", 1.5, None)})')
    s.con.commit()
    s.cur.execute("detach database cat")
    s.cur.execute("detach database val")
    s.con.execute('vacuum')
    s.con.close()

    # 4) pacote .pspx: aponta para o novo .pspc; tabela de derivação só de solda de topo:
    #    símbolo novo R (tê de redução BW) em 3"x2", 2"x1" e 3"x1" (3"x1" não existe na B16.9: o Plant avisa
    #    e o projetista monta tê 3"x2" + redução 2"x1", como faz o revit_para_pcf.py)
    with zipfile.ZipFile(os.path.join(BASE_DIR, BASE + '.pspx')) as zin, zipfile.ZipFile(pspx, 'w') as zout:
        for info in zin.infolist():
            data = zin.read(info.filename)
            if info.filename == '_rels/.rels':
                data = data.replace(f'Target="{BASE}.pspc"'.encode(), f'Target="{NOME}.pspc"'.encode())
            elif info.filename == 'content/branchtable.xml':
                txt = data.decode('utf-8-sig')
                root = ET.fromstring(txt)
                simbs = root.find('BranchSymbols')
                t = next(x for x in simbs if x.find('Name').text == 'T')
                r = copy.deepcopy(t)
                r.find('Name').text = 'R'
                r.find('Description').text = 'Reducing Tee, BW'
                pr = r.find('.//PartReference')
                pr.set('PartFamilyName', desc_tr)
                pr.set('PartFamilyId', str(uuid.UUID(bytes_le=fam_tr)))
                simbs.append(r)
                for it in root.iter('BranchTableItem'):
                    h = float(it.find('Header').get('Value'))
                    b = float(it.find('Branch').get('Value'))
                    if (h, b) in ((3.0, 2.0), (2.0, 1.0), (3.0, 1.0)):
                        for sym in it.iter('BranchSymbol'):
                            sym.text = 'R'
                        log.append(f'derivacao {tam(h)} x {tam(b)} -> te de reducao BW (R)')
                data = ('<?xml version="1.0" encoding="utf-8"?>\n' + ET.tostring(root, encoding='unicode')).encode('utf-8')
            zout.writestr(info, data, compress_type=info.compress_type)
    print('\n'.join(log))
    print('OK', pspx)


if __name__ == '__main__':
    main(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), 'specs'))
