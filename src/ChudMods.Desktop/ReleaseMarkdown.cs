using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace ChudMods.Desktop;

internal static class ReleaseMarkdown
{
    private static Match Match(string text,string pattern)=>Regex.Match(text,pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200));
    public static FlowDocument Document(string? markdown)
    {
        var document=new FlowDocument{FontFamily=new FontFamily("Segoe UI"),FontSize=14,PagePadding=new Thickness(0),TextAlignment=TextAlignment.Left};
        document.SetResourceReference(FlowDocument.ForegroundProperty,"Text");
        string[] lines=(markdown??"").Replace("\r","").Split('\n');
        bool code=false;var buffer=new System.Text.StringBuilder();
        foreach(string original in lines)
        {
            string line=original.TrimEnd();
            if(line.TrimStart().StartsWith("```")){if(code){Code(document,buffer.ToString());buffer.Clear();}code=!code;continue;}
            if(code){buffer.AppendLine(line);continue;}
            if(string.IsNullOrWhiteSpace(line))continue;
            var heading=Match(line,@"^\s{0,3}(#{1,6})\s+(.+?)\s*#*\s*$");
            var bullet=Match(line,@"^\s*(?:[-*+] |\d+[.)] )(.+)$");
            var p=new Paragraph{Margin=new Thickness(0,0,0,10),LineHeight=20};
            if(heading.Success){p.FontSize=heading.Groups[1].Length switch{1=>23,2=>20,3=>17,_=>15};p.FontWeight=FontWeights.SemiBold;p.Margin=new Thickness(0,8,0,10);Inline(p.Inlines,heading.Groups[2].Value);}
            else if(bullet.Success){p.Margin=new Thickness(10,0,0,8);p.Inlines.Add(new Run("• "));Inline(p.Inlines,bullet.Groups[1].Value);}
            else {if(line.StartsWith("> ")){line=line[2..];p.BorderThickness=new Thickness(3,0,0,0);p.Padding=new Thickness(8,0,0,0);p.SetResourceReference(Paragraph.BorderBrushProperty,"Line");}Inline(p.Inlines,line);}
            document.Blocks.Add(p);
        }
        if(code)Code(document,buffer.ToString());
        if(document.Blocks.Count==0)document.Blocks.Add(new Paragraph(new Run("No release notes provided for this version.")));
        return document;
    }
    private static void Code(FlowDocument document,string text)
    {
        var p=new Paragraph(new Run(text.TrimEnd())){FontFamily=new FontFamily("Consolas"),FontSize=12,Padding=new Thickness(8),Margin=new Thickness(0,0,0,10)};
        p.SetResourceReference(Paragraph.BackgroundProperty,"Panel");document.Blocks.Add(p);
    }
    private static void Inline(InlineCollection content,string text)
    {
        const string pattern=@"(`[^`]+`|\*\*[^*]+\*\*|__[^_]+__|~~[^~]+~~|\[[^\]]+\]\(https?://[^\s)]+\)|\*[^*]+\*|_[^_]+_)";
        while(text.Length>0)
        {
            var match=Match(text,pattern);if(!match.Success){content.Add(new Run(text));break;}
            if(match.Index>0)content.Add(new Run(text[..match.Index]));string token=match.Value;
            if(token[0]=='['){int split=token.IndexOf("](",StringComparison.Ordinal);var uri=new Uri(token[(split+2)..^1]);var link=new Hyperlink(new Run(token[1..split])){NavigateUri=uri};link.SetResourceReference(Hyperlink.ForegroundProperty,"Accent");link.RequestNavigate+=(_,e)=>{try{Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri){UseShellExecute=true})?.Dispose();}catch{}e.Handled=true;};content.Add(link);}
            else if(token[0]=='`'){var run=new Run(token[1..^1]){FontFamily=new FontFamily("Consolas")};run.SetResourceReference(Run.BackgroundProperty,"Panel");content.Add(run);}
            else if(token.StartsWith("**")||token.StartsWith("__"))content.Add(new Bold(new Run(token[2..^2])));
            else if(token.StartsWith("~~"))content.Add(new Run(token[2..^2]){TextDecorations=TextDecorations.Strikethrough});
            else content.Add(new Italic(new Run(token[1..^1])));
            text=text[(match.Index+match.Length)..];
        }
    }
}
