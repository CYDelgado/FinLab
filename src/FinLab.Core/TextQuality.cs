using System.Globalization;
using System.Text;

namespace FinLab.Core;

public static class TextQuality
{
    // Deliberately conservative; not a language classifier. A clean-looking but wrongly
    // mapped text layer can still pass, so an explicit OCR option is essential.
    public static string Status(IReadOnlyList<PdfWord> words,double width,double height)
    {
        if(words.Count==0)return "no-text";
        if(!double.IsFinite(width)||!double.IsFinite(height)||width<=0||height<=0)return "unusable-text";
        long chars=0,bad=0,offPage=0,longToken=0,letters=0,oddSymbols=0;
        foreach(var word in words)
        {
            var n=word.Text.Length;
            chars+=n;
            if(n>160)longToken+=n;
            if(!double.IsFinite(word.X)||!double.IsFinite(word.Y)||!double.IsFinite(word.Width)||!double.IsFinite(word.Height)
                ||word.Width<0||word.Height<0||word.X < -12||word.Y < -12||word.X+word.Width>width+12||word.Y+word.Height>height+12)
                offPage+=n;
            foreach(var rune in word.Text.EnumerateRunes())
            {
                var c=Rune.GetUnicodeCategory(rune);
                if(c is UnicodeCategory.Control or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate
                    ||rune.Value==0xfffd)bad++;
                if(Rune.IsLetterOrDigit(rune))letters++;
                if(c is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol && rune.Value is not (0x20ac or 0x00b0 or 0x002b or 0x003d))oddSymbols++;
            }
        }
        if(bad>=3&&bad*20>=chars||offPage*5>chars||longToken*4>chars||
            chars>=30&&(letters*4<chars&&oddSymbols*3>chars))return "unusable-text";
        return chars<30?"sparse-text":"text";
    }
}
