# Regenerates src/UiFields.g.cs (typed fields for every x:Name in src/xaml/Main.xaml).
# Run after adding or renaming named controls in Main.xaml:  python tools\fields.py
import re, os
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
main = open(os.path.join(ROOT, 'src', 'xaml', 'Main.xaml'), encoding='utf-8-sig').read()
names = []
for m in re.finditer(r'<([A-Za-z]+)\b[^<>]*?\bx:Name="(\w+)"', main):
    if m.group(2) not in [n for _, n in names]:
        names.append((m.group(1), m.group(2)))
lines = ['// Typed fields for every named control in xaml/Main.xaml (regenerate with: python tools/fields.py)', 'using System.Windows;', 'using System.Windows.Controls;',
         'using System.Windows.Controls.Primitives;', 'using System.Windows.Shapes;', 'using System.Windows.Documents;', '',
         'namespace Cobalt', '{', '    public partial class MainUi', '    {']
lines += ['        internal %s %s;' % (t, n) for t, n in names]
lines += ['', '        void BindFields()', '        {']
lines += ['            %s = (%s)Find("%s");' % (n, t, n) for t, n in names]
lines += ['        }', '    }', '}', '']
open(os.path.join(ROOT, 'src', 'UiFields.g.cs'), 'w', encoding='utf-8', newline='\r\n').write('\n'.join(lines))
print('fields:', len(names))
