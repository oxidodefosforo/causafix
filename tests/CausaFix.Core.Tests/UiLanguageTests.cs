using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CausaFix.Core.Tests
{
    /// <summary>
    /// The whole suite and its installer are in English: no Spanish text in string literals of the source (C#), in
    /// visible XAML attributes and texts, or in the installer scripts. Comments are not checked. User data, Revit names
    /// and test fixtures are outside src/ and install/, so they are not affected.
    /// </summary>
    public static class UiLanguageTests
    {
        private static readonly Regex Spanish = new Regex(
            @"[áéíóúñ¿¡ÁÉÍÓÚÑ]|\b(de|del|la|las|los|el|en|para|con|sin|una|que|por|se|está|esta|este|vista|vistas|plano|planos|nivel|niveles|archivo|archivos|carpeta|guardar|eliminar|elimina|eliminad[oa]s?|cancelar|aceptar|cerrar|abrir|crear|nueva|nuevo|ninguna|ninguno|todas|todos|seleccionar|revisión|elementos|modelo|clave|texto|aplicar|borrar|hay|puede|pueden|ya|también|antes|después|solo|cambios|cambio|filas|columnas|vínculos?|imágenes|leyendas?|tablas?|conserv\w+|informe|resultado|opciones|nombre|número|motivo|mensaje|acción|mostrar|actualizar|parámetros?|categorías?|notas?|grupos?|hojas?|libro|valores|exportar|importar|revisar|errores|aviso|advertencia|listo|cargando|leyendo|ningún|cada|desde|hasta|cuando|donde|porque|pero|más|aquí|ahora|vacío|vacía|inválid[oa]|válid[oa])\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>True when the text contains Spanish words or Spanish-only characters.</summary>
        public static bool IsSpanish(string text) => !string.IsNullOrEmpty(text) && text.IndexOf("un-checked", StringComparison.Ordinal) < 0 && Spanish.IsMatch(text);

        private static readonly Regex XamlAttr = new Regex(@"\b(Text|Content|Header|ToolTip|Title|Value|InputGestureText)=""([^""]*)""", RegexOptions.CultureInvariant);
        private static readonly Regex XamlInner = new Regex(@">([^<>{}]*[A-Za-zÀ-ÿ][^<>{}]*)<", RegexOptions.CultureInvariant);

        private static string RepoRoot()
        {
            var d = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "CausaFix.sln"))) d = d.Parent;
            return d?.FullName;
        }

        /// <summary>String literals of C# source with their line, skipping comments and char literals.</summary>
        public static IEnumerable<KeyValuePair<int, string>> CsStrings(string src)
        {
            int i = 0, n = src.Length, line = 1;
            while (i < n)
            {
                char c = src[i];
                if (c == '\n') { line++; i++; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '/') { int j = src.IndexOf('\n', i); i = j < 0 ? n : j; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '*') { int j = src.IndexOf("*/", i + 2, StringComparison.Ordinal); if (j < 0) j = n - 2; line += src.Substring(i, j - i).Count(x => x == '\n'); i = j + 2; continue; }
                if (c == '\'') { int j = i + 1; while (j < n && src[j] != '\'') j += src[j] == '\\' ? 2 : 1; i = j + 1; continue; }
                bool verbatim = c == '@' && i + 1 < n && src[i + 1] == '"';
                if (c == '$' && i + 1 < n && src[i + 1] == '"') { i++; c = '"'; }
                if (verbatim)
                {
                    var sb = new StringBuilder(); int j = i + 2;
                    while (j < n) { if (src[j] == '"' && j + 1 < n && src[j + 1] == '"') { sb.Append('"'); j += 2; continue; } if (src[j] == '"') break; sb.Append(src[j]); j++; }
                    yield return new KeyValuePair<int, string>(line, sb.ToString());
                    line += sb.ToString().Count(x => x == '\n'); i = j + 1; continue;
                }
                if (c == '"')
                {
                    var sb = new StringBuilder(); int j = i + 1;
                    while (j < n && src[j] != '"' && src[j] != '\n') { if (src[j] == '\\' && j + 1 < n) { sb.Append(src[j + 1]); j += 2; continue; } sb.Append(src[j]); j++; }
                    yield return new KeyValuePair<int, string>(line, sb.ToString());
                    i = j + 1; continue;
                }
                i++;
            }
        }

        public static IEnumerable<KeyValuePair<int, string>> XamlStrings(string src)
        {
            src = Regex.Replace(src, "<!--.*?-->", m => new string('\n', m.Value.Count(x => x == '\n')), RegexOptions.Singleline);
            foreach (Match m in XamlAttr.Matches(src)) yield return new KeyValuePair<int, string>(src.Substring(0, m.Index).Count(x => x == '\n') + 1, m.Groups[2].Value);
            foreach (Match m in XamlInner.Matches(src)) yield return new KeyValuePair<int, string>(src.Substring(0, m.Index).Count(x => x == '\n') + 1, m.Groups[1].Value.Trim());
        }

        public static IEnumerable<KeyValuePair<int, string>> ScriptStrings(string src)
        {
            int k = 0;
            foreach (var l in src.Split('\n'))
            {
                k++;
                string t = l.Trim();
                if (t.StartsWith("#", StringComparison.Ordinal) || t.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || t.StartsWith("<!--", StringComparison.Ordinal)) continue;
                foreach (Match m in Regex.Matches(l, "\"([^\"]*)\"|'([^']*)'")) yield return new KeyValuePair<int, string>(k, m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                if (t.StartsWith("echo", StringComparison.OrdinalIgnoreCase)) yield return new KeyValuePair<int, string>(k, t);
            }
        }

        public static List<string> SpanishTexts(string root)
        {
            var hits = new List<string>();
            var files = Directory.GetFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
                            && f.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0
                            && f.IndexOf(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) < 0)
                .Concat(Directory.GetFiles(Path.Combine(root, "install")));
            foreach (var f in files)
            {
                string src = File.ReadAllText(f, Encoding.UTF8);
                var strings = f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? CsStrings(src)
                            : f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? XamlStrings(src) : ScriptStrings(src);
                foreach (var s in strings)
                {
                    // Identifiers, paths and format strings are not text; "un-checked" is English.
                    if (Regex.IsMatch(s.Value, @"^[\w.\\/\-:*{}]+$") || s.Value.IndexOf("un-checked", StringComparison.Ordinal) >= 0) continue;
                    if (Spanish.IsMatch(s.Value)) hits.Add(f.Substring(root.Length + 1) + ":" + s.Key + "  " + (s.Value.Length > 120 ? s.Value.Substring(0, 120) + "…" : s.Value));
                }
            }
            return hits;
        }

        [Test]
        public static void NoSpanishTextInTheSuiteOrTheInstaller()
        {
            string root = RepoRoot();
            if (root == null) { Console.WriteLine("        (source tree not found: check skipped)"); return; }
            var hits = SpanishTexts(root);
            Assert.True(hits.Count == 0, hits.Count + " Spanish text(s):\n" + string.Join("\n", hits.Take(40)));
        }

        [Test]
        public static void TheScannerFindsSpanishAndIgnoresComments()
        {
            var cs = "// Eliminar documentación\nvar a = \"Delete documentation\"; var b = \"Eliminar vistas\"; char c = '\"';";
            var found = CsStrings(cs).Where(s => Spanish.IsMatch(s.Value)).Select(s => s.Value).ToList();
            Assert.Equal("Eliminar vistas", string.Join("|", found));
            var xaml = "<!-- Texto -->\n<Button Content=\"Cancel\" ToolTip=\"Cierra sin cambiar nada\" />\n<TextBlock>Notas</TextBlock>";
            Assert.Equal(2, XamlStrings(xaml).Count(s => Spanish.IsMatch(s.Value)));
        }
    }
}
