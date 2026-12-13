from pathlib import Path
p=Path(__file__).with_name('Read-AutodeskMetadata.ps1')
t=p.read_text(encoding='utf-8-sig').replace('Bolt|Weld|Anchor|FilerObject$|AtomicElement$|ConstructionElement$|DatabaseManager$|DocumentAccess$', 'Detail|Drawing|Scale|Sheet|Page|KernelServices$|DatabaseManager$')
t=t.replace("$files=@(foreach($name in 'ASObjectsMgd.dll','ASMgd.dll','ASCADLinkMgd.dll'){", "$files=@(foreach($name in (Get-ChildItem -LiteralPath $advs -Filter 'AS*Mgd*.dll').Name){")
p.with_name('Read-DetailMetadata.ps1').write_text(t,encoding='utf-8-sig')
