"""Rough count of UI-looking string literals per area that aren't wrapped in L() yet (docs/localization-plan.md).
Usage: python tools/i18n-count.py [out.json]   (the optional JSON lists every file with its count)"""
import os, re, collections, sys, json
os.chdir(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "RenoDXCommander"))
lit = re.compile(r'\$?@?"([^"\\]*(?:\\.[^"\\]*)*)"')
res = {}
for dp, dn, fn in os.walk('.'):
    dn[:] = [d for d in dn if d not in ('obj', 'bin')]
    for f in fn:
        if not f.endswith('.cs'):
            continue
        p = os.path.join(dp, f)[2:].replace('\\', '/')
        n = 0
        for line in open(p, encoding='utf-8-sig'):
            s = line.strip()
            if s.startswith('//') or 'Log(' in s or 'CrashReporter' in s or ' L(' in s or '(L(' in s:
                continue
            for m in lit.finditer(line):
                v = m.group(1)
                if re.search(r'[A-Za-z]{2,}\s+[A-Za-z]{2,}', v) or re.fullmatch(r'[A-Z][a-z]+', v):
                    n += 1
        if n:
            res[p] = n


def grp(p):
    b = os.path.basename(p)
    for d in ('Services/', 'ViewModels/', 'Overlay/', 'Controls/', 'Models/'):
        if p.startswith(d):
            return d
    for pre in ['SettingsHandler', 'DetailPanelBuilder.Overrides', 'DetailPanelBuilder.NeuralRendering', 'DetailPanelBuilder.Extras',
                'DetailPanelBuilder.Experimental', 'DetailPanelBuilder', 'DetailLayoutHost', 'MainWindow.Events', 'MainWindow',
                'DialogService', 'InstallEventHandler', 'CardBuilder', 'TabsTheme', 'CogDialog']:
        if b.startswith(pre):
            return pre
    return 'other'


groups = collections.Counter(); files = collections.Counter()
for p, n in res.items():
    groups[grp(p)] += n; files[grp(p)] += 1
for g, n in groups.most_common():
    print(f'{g:35} {n:5} strings in {files[g]} files')
print('total', sum(groups.values()), len(res))
if len(sys.argv) > 1:
    json.dump(res, open(sys.argv[1], 'w'), indent=0)
