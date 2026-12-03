const tokens = {
  // Signal orange: the one accent. Light uses a deeper tone so text on white passes contrast.
  Accent:        ['#C2401C', '#FF6B3D'],
  AccentHover:   ['#9E3315', '#FF8A60'],
  AccentPressed: ['#85290F', '#E85A2D'],
  AccentSubtle:  ['#FBEDE7', '#2B1B14'],
  AccentBorder:  ['#E8C3B5', '#4A3226'],
  AccentText:    ['#9E3315', '#FFB79C'],
  Link:          ['#C2401C', '#FF7A4D'],
  OnAccent:      ['#FFFFFF', '#1A0E08'],
  // Graphite / paper surfaces
  Background:    ['#ECECE9', '#141414'],
  Layer:         ['#F6F6F4', '#181817'],
  Surface:       ['#FFFFFF', '#1C1C1B'],
  SurfaceHover:  ['#F7F7F5', '#232322'],
  SurfaceSubtle: ['#EFEFEC', '#121212'],
  SurfaceFooter: ['#FAFAF9', '#1A1A19'],
  NavSelected:   ['#E2E1DD', '#1E1E1D'],
  SegmentSelected: ['#FFFFFF', '#2C2C2A'],
  ChipText:      ['#3D3C38', '#D6D5D0'],
  Border:        ['#E2E1DD', '#262625'],
  ControlBorder: ['#E2E1DD', '#2C2C2A'],
  BorderStrong:  ['#CFCEC9', '#3A3A38'],
  Hairline:      ['#EFEFEC', '#232322'],
  Track:         ['#E7E6E2', '#2C2C2A'],
  Disabled:      ['#E2E1DD', '#2C2C2A'],
  TextPrimary:   ['#161615', '#EDEDEA'],
  TextSecondary: ['#5E5D58', '#A3A29D'],
  TextTertiary:  ['#75746F', '#8A8984'],
  TextNav:       ['#3D3C38', '#C9C8C3'],
  // Status
  Success:       ['#2F7A45', '#7BC48F'],
  SuccessSubtle: ['#E8F2EA', '#17231A'],
  Warning:       ['#8F6410', '#E8B04B'],
  WarningText:   ['#7A550D', '#F3C978'],
  WarningSubtle: ['#FBF3E2', '#221D13'],
  WarningBorder: ['#E9D3A3', '#5A4318'],
  Danger:        ['#B23A2A', '#F07A6A'],
  DangerSubtle:  ['#FBEAE7', '#241715'],
  DangerBorder:  ['#EBC2BB', '#4A2A25'],
  DropZone:      ['#FFFFFF', '#1A1A19'],
};
const sysAccent = {
  // Order: base, Light1-3, Dark1-3. WinUI fills accent buttons with Dark1 in light theme and Light2 in dark theme.
  Light: ['#D0552F','#DE7653','#EBA084','#F3C2AE','#C2401C','#A8361A','#85290F'],
  Dark:  ['#C84A22','#E85A2D','#FF6B3D','#FF8A60','#A33B1A','#85290F','#6A200B'],
};
const hc = {
  Accent:'SystemColorHighlightColor', AccentHover:'SystemColorHighlightColor', AccentPressed:'SystemColorHighlightColor',
  AccentSubtle:'SystemColorWindowColor', AccentBorder:'SystemColorHighlightColor', AccentText:'SystemColorWindowTextColor',
  Link:'SystemColorHotlightColor', OnAccent:'SystemColorHighlightTextColor', Background:'SystemColorWindowColor',
  Layer:'SystemColorWindowColor', Surface:'SystemColorWindowColor', SurfaceHover:'SystemColorWindowColor', SurfaceSubtle:'SystemColorWindowColor',
  SurfaceFooter:'SystemColorWindowColor', NavSelected:'SystemColorHighlightColor', SegmentSelected:'SystemColorHighlightColor', ChipText:'SystemColorWindowTextColor',
  Border:'SystemColorWindowTextColor', ControlBorder:'SystemColorWindowTextColor', BorderStrong:'SystemColorWindowTextColor',
  Hairline:'SystemColorWindowTextColor', Track:'SystemColorWindowColor', Disabled:'SystemColorWindowColor',
  TextPrimary:'SystemColorWindowTextColor', TextSecondary:'SystemColorWindowTextColor', TextTertiary:'SystemColorGrayTextColor',
  TextNav:'SystemColorWindowTextColor',
  Success:'SystemColorWindowTextColor', SuccessSubtle:'SystemColorWindowColor',
  Warning:'SystemColorWindowTextColor', WarningText:'SystemColorWindowTextColor', WarningSubtle:'SystemColorWindowColor', WarningBorder:'SystemColorWindowTextColor',
  Danger:'SystemColorWindowTextColor', DangerSubtle:'SystemColorWindowColor', DangerBorder:'SystemColorWindowTextColor',
  DropZone:'SystemColorWindowColor',
};
let o = `<!-- Generated from the token table in tools/gen-colors.js. Edit there, not here. -->
<ResourceDictionary
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <!--
      Convert Studio palette: graphite and paper neutrals with one signal-orange accent.
      System accent colours are overridden so built-in controls (progress, toggles, focus) share it.
      Brushes live inside each theme dictionary so they update when the theme changes at runtime.
    -->
    <ResourceDictionary.ThemeDictionaries>
`;
for (const [theme, idx] of [['Light',0],['Dark',1]]) {
  o += `        <ResourceDictionary x:Key="${theme}">\n`;
  for (const [k,v] of Object.entries(tokens)) o += `            <Color x:Key="Cs${k}">${v[idx]}</Color>\n`;
  for (const k of Object.keys(tokens)) o += `            <SolidColorBrush x:Key="Cs${k}Brush" Color="${tokens[k][idx]}" />\n`;
  const names = ['SystemAccentColor','SystemAccentColorLight1','SystemAccentColorLight2','SystemAccentColorLight3','SystemAccentColorDark1','SystemAccentColorDark2','SystemAccentColorDark3'];
  names.forEach((n,i)=> o += `            <Color x:Key="${n}">${sysAccent[theme][i]}</Color>\n`);
  o += `        </ResourceDictionary>\n`;
}
o += `        <ResourceDictionary x:Key="HighContrast">\n`;
for (const [k,v] of Object.entries(hc)) o += `            <SolidColorBrush x:Key="Cs${k}Brush" Color="{ThemeResource ${v}}" />\n`;
o += `        </ResourceDictionary>\n    </ResourceDictionary.ThemeDictionaries>\n</ResourceDictionary>\n`;
require('fs').writeFileSync(process.argv[2], o);
