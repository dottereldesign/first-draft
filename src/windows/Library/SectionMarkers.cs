namespace MusicLab;

public static class SectionMarkers
{
    public static SectionMarker Save(Project p,string? id,string name,double position)
    {
        name=name.Trim();
        if(name.Length is <1 or >60)throw new InvalidOperationException("Give the marker a name between 1 and 60 characters.");
        if(!double.IsFinite(position)||position<0||position>=p.Duration)throw new InvalidOperationException("Place the marker inside the instrumental.");
        var marker=id==null?new SectionMarker():p.Markers.Find(m=>m.Id==id)??throw new InvalidOperationException("This marker no longer exists.");
        marker.Name=name;marker.Position=position;
        if(id==null)p.Markers.Add(marker);
        p.Markers=p.Markers.OrderBy(m=>m.Position).ToList();return marker;
    }
}
