using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace MusicLab;

public record RhymeWord(string Word,int? Syllables,double Score);
public record RhymeResults(string Query,IReadOnlyList<RhymeWord> Perfect,IReadOnlyList<RhymeWord> Near,IReadOnlyList<RhymeWord> Phrases,IReadOnlyList<RhymeWord> Sounds);

public static class RhymeService
{
    sealed class DatamuseWord
    {
        [JsonPropertyName("word")] public string Word { get; set; } = "";
        [JsonPropertyName("score")] public double Score { get; set; }
        [JsonPropertyName("numSyllables")] public int? Syllables { get; set; }
    }

    static readonly HttpClient Client=new(){BaseAddress=new Uri("https://api.datamuse.com/"),Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=2_000_000};
    static readonly ConcurrentDictionary<string,RhymeResults> Cache=new(StringComparer.OrdinalIgnoreCase);

    static RhymeService()=>Client.DefaultRequestHeaders.UserAgent.ParseAdd("FirstDraft/0.17.0 (+https://github.com/dottereldesign/first-draft)");

    public static async Task<RhymeResults> Find(string value,CancellationToken cancellationToken=default)
    {
        string word=RhymeLookup.Word(value);
        if(Cache.TryGetValue(word,out var saved))return saved;
        string query=Uri.EscapeDataString(word);
        var perfectTask=Get("words?rel_rhy="+query+"&md=sf&max=160",cancellationToken);
        var nearTask=Get("words?rel_nry="+query+"&md=sf&max=160",cancellationToken);
        var soundsTask=Get("words?sl="+query+"&md=sf&max=100",cancellationToken);
        await Task.WhenAll(perfectTask,nearTask,soundsTask);
        var perfectRaw=await perfectTask;var nearRaw=await nearTask;var soundsRaw=await soundsTask;
        var phrases=perfectRaw.Concat(nearRaw).Where(x=>x.Word.Contains(' ')).GroupBy(x=>x.Word,StringComparer.OrdinalIgnoreCase).Select(x=>x.OrderByDescending(y=>y.Score).First()).Take(80).Select(Map).ToArray();
        var result=new RhymeResults(word,
            perfectRaw.Where(x=>!x.Word.Contains(' ')&&!x.Word.Equals(word,StringComparison.OrdinalIgnoreCase)).Take(100).Select(Map).ToArray(),
            nearRaw.Where(x=>!x.Word.Contains(' ')&&!x.Word.Equals(word,StringComparison.OrdinalIgnoreCase)).Take(100).Select(Map).ToArray(),
            phrases,
            soundsRaw.Where(x=>!x.Word.Equals(word,StringComparison.OrdinalIgnoreCase)).Take(80).Select(Map).ToArray());
        if(Cache.Count>=256)Cache.Clear();Cache[word]=result;return result;
    }

    static async Task<List<DatamuseWord>> Get(string uri,CancellationToken cancellationToken)
    {
        try{return (await Client.GetFromJsonAsync<List<DatamuseWord>>(uri,Json.Options,cancellationToken)??[]).Where(x=>x!=null&&!string.IsNullOrWhiteSpace(x.Word)&&x.Word.Length<=120&&!x.Word.Any(char.IsControl)&&x.Syllables is null or >=1 and <=32).ToList();}
        catch(OperationCanceledException) when(!cancellationToken.IsCancellationRequested){throw new InvalidOperationException("The rhyme search timed out. Check your internet connection and try again.");}
        catch(HttpRequestException ex){throw new InvalidOperationException("The rhyme service is unavailable right now. Your writing is still saved.",ex);}
    }

    static RhymeWord Map(DatamuseWord word)=>new(word.Word,word.Syllables,word.Score);
}
