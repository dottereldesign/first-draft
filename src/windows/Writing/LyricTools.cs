using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicLab;

public static class LyricWriting
{
    public static string NormalizeText(string? text)=>(text??"").Replace("\r\n","\n").Replace('\r','\n');

    public static List<int?> Targets(string text,IReadOnlyList<int?>? values)
    {
        return NormalizeText(text).Split('\n').Select((line,i)=>
            !string.IsNullOrWhiteSpace(line)&&values!=null&&i<values.Count&&values[i] is >=1 and <=20 ? values[i] : null).ToList();
    }

    public static void Normalize(Writing writing)
    {
        writing.Text=NormalizeText(writing.Text);writing.Syllables??=[];
        writing.Lines??=[];writing.Revisions??=[];
        var textLines=writing.Text.Split('\n');
        var normalized=new List<WritingLine>(textLines.Length);
        for(int i=0;i<textLines.Length;i++)
        {
            var source=i<writing.Lines.Count?writing.Lines[i]??new WritingLine():new WritingLine();
            source.Id=ValidId(source.Id)?source.Id:Guid.NewGuid().ToString("N");
            source.Syllables=!string.IsNullOrWhiteSpace(textLines[i])&&(source.Syllables??(i<writing.Syllables.Count?writing.Syllables[i]:null)) is >=1 and <=20
                ? source.Syllables??writing.Syllables[i] : null;
            source.RhymeGroup=NormalizeRhyme(source.RhymeGroup);
            source.Alternatives=(source.Alternatives??[]).Select(x=>NormalizeText(x).Replace('\n',' ').Trim()).Where(x=>x.Length>0).Select(x=>x.Length<=500?x:x[..500]).Distinct().Take(20).ToList();
            normalized.Add(source);
        }
        writing.Lines=normalized;writing.Syllables=normalized.Select(x=>x.Syllables).ToList();
        writing.Revisions=writing.Revisions.Where(x=>x!=null).OrderByDescending(x=>x.Created).Take(30).ToList();
        foreach(var revision in writing.Revisions)
        {
            revision.Text=NormalizeText(revision.Text??"");revision.Lines??=[];
        }
    }

    static bool ValidId(string? id)=>!string.IsNullOrWhiteSpace(id)&&id.Length<=64&&Regex.IsMatch(id,@"\A[A-Za-z0-9_-]+\z");
    static string? NormalizeRhyme(string? value)
    {
        value=value?.Trim().ToUpperInvariant();return value is {Length:1}&&value[0] is >= 'A' and <= 'H'?value:null;
    }

    static List<WritingLine> ReadLines(JsonElement draft,string text,Writing writing)
    {
        if(!draft.TryGetProperty("lines",out var value))
        {
            var fallback=Json.Clone(writing.Lines);
            while(fallback.Count<text.Split('\n').Length)fallback.Add(new WritingLine());
            if(fallback.Count>text.Split('\n').Length)fallback.RemoveRange(text.Split('\n').Length,fallback.Count-text.Split('\n').Length);
            return fallback;
        }
        if(value.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Lyric line details must be a list.");
        var lines=Json.Decode<List<WritingLine>>(value.GetRawText());
        if(lines.Count!=text.Split('\n').Length)throw new InvalidDataException("Lyric line details no longer match the writing.");
        return lines;
    }

    static void RememberRevision(Writing writing)
    {
        if(string.IsNullOrWhiteSpace(writing.Text))return;
        var latest=writing.Revisions.OrderByDescending(x=>x.Created).FirstOrDefault();
        if(latest?.Text==writing.Text)return;
        if(latest!=null&&DateTime.UtcNow-writing.Updated<TimeSpan.FromSeconds(30))return;
        writing.Revisions.Insert(0,new WritingRevision{Text=writing.Text,Lines=Json.Clone(writing.Lines)});
        if(writing.Revisions.Count>30)writing.Revisions.RemoveRange(30,writing.Revisions.Count-30);
    }

    // Both autosave and closing the window use the same text + annotation update.
    public static void Apply(Writing writing,JsonElement draft)
    {
        Normalize(writing);
        string text=draft.TryGetProperty("text",out var body)?NormalizeText(body.GetString()??""):writing.Text;
        if(text.Length>500_000)throw new InvalidDataException("This writing is too large to save safely.");
        List<int?>? targets=writing.Syllables;
        if(draft.TryGetProperty("syllables",out var counts))
        {
            if(counts.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("Syllable targets must be a list.");
            targets=counts.EnumerateArray().Select(x=>x.ValueKind==JsonValueKind.Number&&x.TryGetInt32(out int n)?(int?)n:null).ToList();
        }
        if(text!=writing.Text)RememberRevision(writing);
        string newTitle=draft.TryGetProperty("title",out var title)?title.GetString()??"":writing.Title;
        if(newTitle.Length>1_000)throw new InvalidDataException("This writing title is too long to save safely.");
        writing.Title=newTitle;
        writing.Text=text;writing.Lines=ReadLines(draft,text,writing);
        if(!draft.TryGetProperty("lines",out _))
            for(int i=0;i<writing.Lines.Count;i++)writing.Lines[i].Syllables=i<targets.Count?targets[i]:null;
        // The legacy array describes the old line positions. Once there is
        // fresh metadata, a null count is intentional and must not inherit
        // the target that used to occupy that index before an insertion.
        writing.Syllables=[];
        Normalize(writing);writing.Updated=DateTime.UtcNow;
    }

    public static void Restore(Writing writing,string revisionId)
    {
        Normalize(writing);var revision=writing.Revisions.Find(x=>x.Id==revisionId)??throw new InvalidDataException("Writing version not found.");
        if(writing.Text!=revision.Text)writing.Revisions.Insert(0,new WritingRevision{Text=writing.Text,Lines=Json.Clone(writing.Lines)});
        writing.Text=revision.Text;writing.Lines=Json.Clone(revision.Lines);Normalize(writing);writing.Updated=DateTime.UtcNow;
        if(writing.Revisions.Count>30)writing.Revisions.RemoveRange(30,writing.Revisions.Count-30);
    }

    public static List<int?> Passage(Writing? source,string words)
    {
        if(source==null)return Targets(words,null);
        string original=NormalizeText(source.Text),passage=NormalizeText(words);
        int offset=original.IndexOf(passage,StringComparison.Ordinal);
        if(offset<0)return Targets(words,null);
        var counts=Targets(original,source.Syllables);
        var result=new List<int?>();
        foreach(var line in passage.Split('\n'))
        {
            int index=original[..offset].Count(c=>c=='\n');
            bool fullStart=offset==0||original[offset-1]=='\n';
            bool fullEnd=offset+line.Length==original.Length||original[offset+line.Length]=='\n';
            result.Add(fullStart&&fullEnd&&index<counts.Count?counts[index]:null);
            offset+=line.Length+1;
        }
        return Targets(passage,result);
    }
}

public static class RhymeLookup
{
    public static string Word(string value)
    {
        value=value.Trim();
        if(value.Length is <1 or >80||!Regex.IsMatch(value,@"\A[\p{L}\p{M}]+(?:['’\-][\p{L}\p{M}]+)*\z"))
            throw new InvalidDataException("Choose one word to look up in a rhyme dictionary.");
        return value;
    }
    public static string Url(string word,string provider="rhymezone")
    {
        word=Word(word);
        // Accept a word and an allowlisted provider, never an arbitrary URL or shell command.
        string slug=Uri.EscapeDataString(word.Replace('’','\'').ToLowerInvariant());
        return provider switch
        {
            "rhymezone"=>"https://www.rhymezone.com/r/rhyme.cgi?Word="+Uri.EscapeDataString(word)+"&typeofrhyme=perfect&org1=syl&org2=l&org3=y",
            "lazyjot"=>"https://lazyjot.com/rhyme-dictionary/"+slug,
            "rhymer"=>"https://www.rhymer.com/"+slug+".html",
            "rappad"=>"https://www.rappad.co/rhymes-with/"+slug,
            _=>throw new InvalidDataException("Choose a supported rhyme dictionary.")
        };
    }
}
