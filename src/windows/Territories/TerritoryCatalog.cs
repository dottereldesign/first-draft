using System.Text.Json;

namespace MusicLab;

public sealed class TerritoryCatalog
{
    public sealed record Area(string Id,string Name,double[][][][] Polygons,double West,double South,double East,double North);
    public IReadOnlyList<Area> Areas { get; }
    public const string Version = "linz-christchurch-2026-09-05";

    public TerritoryCatalog(string path)
    {
        using var doc=JsonDocument.Parse(File.ReadAllText(path));
        var areas=new List<Area>();
        foreach(var feature in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var properties=feature.GetProperty("properties");var geometry=feature.GetProperty("geometry");
            string name=properties.GetProperty("name").GetString()!;
            string id="linz-"+properties.GetProperty("id").GetInt32();
            var coordinates=geometry.GetProperty("coordinates");
            static double[][][] Polygon(JsonElement polygon)=>polygon.EnumerateArray().Select(r=>r.EnumerateArray().Select(p=>p.EnumerateArray().Select(n=>n.GetDouble()).Take(2).ToArray()).ToArray()).ToArray();
            var polygons=geometry.GetProperty("type").GetString()=="Polygon"?new[]{Polygon(coordinates)}:coordinates.EnumerateArray().Select(Polygon).ToArray();
            var points=polygons.SelectMany(p=>p).SelectMany(r=>r).ToArray();
            if(points.Length<4||points.Any(p=>p.Length!=2||!double.IsFinite(p[0])||!double.IsFinite(p[1])))throw new InvalidDataException("Invalid territory boundary.");
            areas.Add(new(id,name,polygons,points.Min(p=>p[0]),points.Min(p=>p[1]),points.Max(p=>p[0]),points.Max(p=>p[1])));
        }
        if(areas.Count!=88||areas.Select(a=>a.Id).Distinct().Count()!=88)throw new InvalidDataException("The Christchurch catalogue must contain the 88 unique suburb boundaries.");
        Areas=areas.OrderBy(a=>a.Name,StringComparer.Ordinal).ToArray();
    }
    public Area Get(string id)=>Areas.FirstOrDefault(a=>a.Id==id)??throw new InvalidDataException("Choose one of Christchurch's 88 suburbs.");
    public Area? At(double latitude,double longitude)=>Areas.FirstOrDefault(a=>Contains(a,latitude,longitude));
    public static bool Contains(Area area,double latitude,double longitude)
    {
        if(!double.IsFinite(latitude)||!double.IsFinite(longitude)||longitude<area.West||longitude>area.East||latitude<area.South||latitude>area.North)return false;
        return area.Polygons.Any(p=>InRing(p[0],longitude,latitude)&&!p.Skip(1).Any(r=>InRing(r,longitude,latitude)));
    }
    static bool InRing(double[][] ring,double x,double y)
    {
        bool inside=false;
        for(int i=0,j=ring.Length-1;i<ring.Length;j=i++)
        {
            var a=ring[i];var b=ring[j];
            if((a[1]>y)!=(b[1]>y)&&x<(b[0]-a[0])*(y-a[1])/(b[1]-a[1])+a[0])inside=!inside;
        }
        return inside;
    }
    public Area Confirm(double latitude,double longitude,double accuracy)
    {
        if(!double.IsFinite(accuracy)||accuracy is <=0 or >60)throw new InvalidDataException("Location is not precise enough yet. Turn on precise location and try again outdoors.");
        var area=At(latitude,longitude)??throw new InvalidDataException("You are outside the 88 Christchurch territories. Your home-suburb access still works.");
        if(DistanceToBoundary(area,latitude,longitude)<accuracy+3)throw new InvalidDataException("You are close to a suburb boundary. Wait for a clearer location reading or move farther inside the suburb.");
        return area;
    }
    public static double DistanceToBoundary(Area area,double latitude,double longitude)
    {
        double sx=111320*Math.Cos(latitude*Math.PI/180),sy=111320,min=double.MaxValue;
        foreach(var polygon in area.Polygons)foreach(var ring in polygon)
        for(int i=0;i<ring.Length-1;i++)
        {
            double ax=(ring[i][0]-longitude)*sx,ay=(ring[i][1]-latitude)*sy,bx=(ring[i+1][0]-longitude)*sx,by=(ring[i+1][1]-latitude)*sy,dx=bx-ax,dy=by-ay;
            double t=dx*dx+dy*dy>0?Math.Clamp(-(ax*dx+ay*dy)/(dx*dx+dy*dy),0,1):0;
            min=Math.Min(min,Math.Sqrt(Math.Pow(ax+t*dx,2)+Math.Pow(ay+t*dy,2)));
        }
        return min;
    }
    public static double Distance(double lat1,double lon1,double lat2,double lon2)
    {
        double p1=lat1*Math.PI/180,p2=lat2*Math.PI/180,dp=p2-p1,dl=(lon2-lon1)*Math.PI/180;
        double a=Math.Pow(Math.Sin(dp/2),2)+Math.Cos(p1)*Math.Cos(p2)*Math.Pow(Math.Sin(dl/2),2);
        return 6371000*2*Math.Atan2(Math.Sqrt(a),Math.Sqrt(Math.Max(0,1-a)));
    }
}
