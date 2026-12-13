# -*- coding: utf-8 -*-
"""
Registra uma spec (.pspx já copiada para "Spec Sheets") no banco do projeto Plant 3D (Piping.dcf),
do mesmo jeito que o Plant 3D grava as specs que ele mesmo copia: 1 linha em PnPBase (classe
PnPDrawings) + 1 linha em PnPDrawings (PnPType='SPEC').
O Plant 3D precisa estar FECHADO. Faz backup do Piping.dcf antes.

Uso: python registrar_spec_projeto.py <pasta_do_projeto> <NOME_DA_SPEC>
"""
import datetime
import os
import shutil
import sqlite3
import sys
import uuid


def main(proj, nome):
    dcf = os.path.join(proj, 'Piping.dcf')
    pspx = os.path.join(proj, 'Spec Sheets', nome + '.pspx')
    if not os.path.exists(pspx):
        sys.exit(f'nao existe {pspx}')
    if any(f.endswith('.plck') for f in os.listdir(proj)):
        print('AVISO: ha arquivos .plck (projeto aberto no Plant 3D?)')
    bak = dcf + '.bak_' + datetime.datetime.now().strftime('%Y%m%d_%H%M%S')
    shutil.copy2(dcf, bak)
    con = sqlite3.connect(dcf)
    c = con.cursor()
    if c.execute("select count(*) from PnPDrawings where [Dwg Name]=?", (nome + '.pspx',)).fetchone()[0]:
        print('ja registrado')
        return
    ticks = int((datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)
                 - datetime.datetime(1, 1, 1)).total_seconds() * 1e7)
    c.execute("insert into PnPSys_PnPBase_PnPID(d) values (null)")
    pid = c.lastrowid
    c.execute("insert into PnPBase values (?,?,0,0,?,?)", (pid, 'PnPDrawings', uuid.uuid4().bytes_le, ticks))
    cols = [r[1] for r in c.execute("pragma table_info(PnPDrawings)")]
    modelo = dict(zip(cols, c.execute("select * from PnPDrawings where PnPType='SPEC' limit 1").fetchone()))
    modelo.update({'PnPDrawingGuid': str(uuid.uuid4()), 'Dwg Name': nome + '.pspx', 'Title': nome,
                   'Path': pspx, 'PnPRelativePath': os.path.join('Spec Sheets', nome + '.pspx'), 'PnPID': pid})
    c.execute(f"insert into PnPDrawings ({','.join('[' + k + ']' for k in cols)}) values ({','.join('?' * len(cols))})",
              [modelo[k] for k in cols])
    con.commit()
    print('backup:', bak)
    print('registrado:', c.execute("select [Dwg Name], Title, Path, PnPID from PnPDrawings where PnPID=?", (pid,)).fetchall())
    print('integridade:', c.execute("pragma integrity_check").fetchone()[0])


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
