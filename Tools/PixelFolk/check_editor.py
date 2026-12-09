"""Exercise the actual offline wardrobe in headless Chrome; emit a small report."""
from pathlib import Path
import subprocess, re, json, sys
from native_layers import ROOT

def main():
    html=ROOT/'wardrobe.html'
    source=html.read_text(encoding='utf-8')
    script=source.split('<script>',1)[1].split('</script>',1)[0]
    qa=ROOT/'.qa';qa.mkdir(exist_ok=True)
    syntax=subprocess.run(['node','--check'],input=script,capture_output=True,text=True,encoding='utf-8',errors='replace')
    if syntax.returncode:raise RuntimeError(syntax.stderr)
    chrome=Path('C:/Program Files/Google/Chrome/Application/chrome.exe')
    if not chrome.exists():raise RuntimeError('Chrome unavailable for live editor verification')
    args=[str(chrome),'--headless=new','--no-sandbox','--disable-gpu','--no-first-run',
      '--disable-extensions','--disable-background-networking','--allow-file-access-from-files',
      '--hide-scrollbars',f'--user-data-dir={qa/"chrome-profile"}',
      '--window-size=1440,1080','--virtual-time-budget=20000','--dump-dom',
      f'--screenshot={ROOT/"preview_editor.png"}',html.as_uri()+'?selftest=1']
    result=subprocess.run(args,capture_output=True,text=True,encoding='utf-8',errors='replace',timeout=55)
    opening=re.search(r'<body\b([^>]*)>',result.stdout)
    attrs=opening.group(1) if opening else ''
    status=re.search(r'data-selftest="([^"]*)"',attrs)
    error=re.search(r'data-error="([^"]*)"',attrs)
    variants=re.search(r'data-testvariants="(\d+)"',attrs)
    if error:raise RuntimeError(error.group(1))
    if not status or status.group(1)!='passed':
        raise RuntimeError('Browser selftest did not finish: '+attrs+' '+result.stderr[-1000:])
    report={'passed':True,'javascript_syntax':True,'browser':'Chrome headless',
      'real_render_variants':int(variants.group(1)),'png_export_nonempty':True,
      'native_canvas':[1254,1254],'screenshot':'preview_editor.png'}
    (ROOT/'editor_validation.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    print(json.dumps(report,indent=2))

if __name__=='__main__':main()
