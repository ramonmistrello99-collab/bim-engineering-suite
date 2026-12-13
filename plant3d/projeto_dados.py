# -*- coding: utf-8 -*-
"""
Grava nome, descrição e número do projeto Plant 3D (o que o carimbo dos isométricos mostra em
PROJETO / TÍTULO / Nº DO PROJETO), nos mesmos lugares que o Project Setup grava:
  - Project.xml e os *Part.xml (<ProjectName>, <ProjectDescription>);
  - tabela PnPProject de cada banco .dcf (Project_Name, Project_Description, Project_Number),
    com a revisão e o carimbo de tempo da linha (PnPBase) atualizados.
O Plant 3D precisa estar FECHADO. Backup antes, em <projeto>\\_backup\\projeto_dados_<data_hora>.

Uso:  python projeto_dados.py <pasta_projeto> --nome "..." --descricao "..." --numero "..."
"""
import argparse
import datetime
import glob
import os
import re
import shutil
import sqlite3
import subprocess
import sys
from xml.sax.saxutils import escape


def plant_aberto():
    """Só o Plant 3D (acad.exe /product PLNT3D) mexe nesses arquivos; o Advance Steel (/product ADVS) aberto não atrapalha
    (05/11/2026: a sessão do tanque usa o AS o tempo todo). Sem como ler a linha de comando, vale qualquer acad.exe."""
    r = subprocess.run(['powershell', '-NoProfile', '-Command',
                        "(Get-CimInstance Win32_Process -Filter \"Name='acad.exe'\").CommandLine"],
                       capture_output=True, text=True)
    if r.returncode != 0:
        r = subprocess.run(['tasklist', '/FI', 'IMAGENAME eq acad.exe', '/FO', 'CSV', '/NH'], capture_output=True, text=True)
        return 'acad.exe' in r.stdout.lower()
    linhas = [l for l in r.stdout.splitlines() if l.strip()]
    return any('PLNT3D' in l.upper() or '/PRODUCT' not in l.upper() for l in linhas)


def ticks_agora():
    # carimbo de tempo do Plant = ticks .NET (100 ns desde 01/01/0001, UTC)
    d = datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None) - datetime.datetime(1, 1, 1)
    return (d.days * 86400 + d.seconds) * 10_000_000 + d.microseconds * 10


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('projeto')
    ap.add_argument('--nome')
    ap.add_argument('--descricao')
    ap.add_argument('--numero')
    a = ap.parse_args()
    if plant_aberto():
        sys.exit('O AutoCAD/Plant 3D está aberto: feche antes (o Plant regrava esses arquivos).')
    proj = a.projeto
    bk = os.path.join(proj, '_backup', 'projeto_dados_' + datetime.datetime.now().strftime('%Y%m%d_%H%M%S'))
    os.makedirs(bk)
    xmls = [os.path.join(proj, 'Project.xml')] + glob.glob(os.path.join(proj, '*Part.xml'))
    dcfs = glob.glob(os.path.join(proj, '*.dcf'))
    for f in xmls + dcfs:
        shutil.copy2(f, bk)

    for f in xmls:
        bom = open(f, 'rb').read(3) == b'\xef\xbb\xbf'
        t = open(f, encoding='utf-8-sig').read()
        n = t
        if a.nome is not None:
            n = re.sub(r'<ProjectName>.*?</ProjectName>', '<ProjectName>' + escape(a.nome) + '</ProjectName>', n, count=1, flags=re.S)
        if a.descricao is not None:
            n = re.sub(r'<ProjectDescription>.*?</ProjectDescription>', '<ProjectDescription>' + escape(a.descricao) + '</ProjectDescription>', n, count=1, flags=re.S)
        if n != t:
            open(f, 'w', encoding='utf-8-sig' if bom else 'utf-8', newline='').write(n)
            print('xml  ', os.path.basename(f))

    campos = {'Project_Name': a.nome, 'Project_Description': a.descricao, 'Project_Number': a.numero}
    campos = {k: v for k, v in campos.items() if v is not None}
    for f in dcfs:
        c = sqlite3.connect(f)
        if not c.execute("select 1 from sqlite_master where type='table' and name='PnPProject'").fetchone():
            c.close()
            continue
        ids = [r[0] for r in c.execute('select PnPID from PnPProject')]
        sets = ', '.join(f'"{k}" = ?' for k in campos)
        c.execute(f'update PnPProject set {sets}', list(campos.values()))
        c.execute(f'update PnPBase set PnPRevision = PnPRevision + 1, PnPTimestamp = ? where PnPID in ({",".join("?" * len(ids))})',
                  [ticks_agora()] + ids)
        c.commit()
        print('dcf  ', os.path.basename(f), c.execute('select Project_Name, Project_Description, Project_Number from PnPProject').fetchall())
        c.close()
    print('backup:', bk)


if __name__ == '__main__':
    main()
