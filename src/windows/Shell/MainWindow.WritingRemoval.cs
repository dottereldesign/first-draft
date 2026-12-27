using System.Text.Json;

namespace MusicLab;

public sealed partial class MainWindow
{
    bool CanUndoWritingDelete => undo.TryPeek(out var last) && last.Target is WritingRemoval;

    sealed class WritingRemoval
    {
        readonly LibraryStore store;
        readonly List<(Writing note, int index)> removed;
        readonly List<(Project project, string? id)> projects;
        readonly List<(Take take, string? source, string? draft,string? assignment)> takes;
        readonly string? previousActive;
        readonly HashSet<string?> ids;

        public WritingRemoval(LibraryStore store, JsonElement requested)
        {
            this.store = store;
            var data = store.Data;
            ids = requested.EnumerateArray().Select(item => item.GetString()).ToHashSet();
            removed = data.Writings.Select((note,index) => (note,index))
                .Where(x => ids.Contains(x.note.Id)).ToList();
            if (ids.Count == 0 || removed.Count != ids.Count)
                throw new InvalidOperationException("The writing list changed. Select the writings again.");

            previousActive = data.ActiveWritingId;
            projects = data.Projects.Where(p => ids.Contains(p.WritingId)).Select(p => (p,p.WritingId)).ToList();
            takes = data.Projects.SelectMany(p => p.Takes)
                .Where(t => ids.Contains(t.WritingId) || ids.Contains(t.DraftWritingId) || ids.Contains(t.AssignedWritingId))
                .Select(t => (t,t.WritingId,t.DraftWritingId,t.AssignedWritingId)).ToList();
        }

        public void Delete()
        {
            var data = store.Data;
            data.Writings.RemoveAll(note => ids.Contains(note.Id));
            if (ids.Contains(previousActive)) data.ActiveWritingId = null;
            foreach (var (project,_) in projects) project.WritingId = null;
            foreach (var (take,source,draft,assignment) in takes)
            {
                if (ids.Contains(assignment)) take.AssignedWritingId = null;
                if (ids.Contains(source)) take.WritingId = null;
                if (ids.Contains(draft)) take.DraftWritingId = null;
            }
            try { store.Save(); }
            catch { Reinsert(); throw; }
        }

        void Reinsert()
        {
            var data = store.Data;
            foreach (var (note,index) in removed) data.Writings.Insert(Math.Min(index,data.Writings.Count),note);
            if (ids.Contains(previousActive)) data.ActiveWritingId ??= previousActive;
            foreach (var (project,id) in projects) project.WritingId ??= id;
            foreach (var (take,source,draft,assignment) in takes)
            {
                if (ids.Contains(assignment)) take.AssignedWritingId ??= assignment;
                if (ids.Contains(source)) take.WritingId ??= source;
                if (ids.Contains(draft)) take.DraftWritingId ??= draft;
            }
        }

        public void Restore()
        {
            var data = store.Data;
            var active = data.ActiveWritingId;
            Reinsert();
            try { store.Save(); }
            catch
            {
                data.ActiveWritingId = active;
                data.Writings.RemoveAll(note => ids.Contains(note.Id));
                foreach (var (project,id) in projects)
                    if (project.WritingId == id) project.WritingId = null;
                foreach (var (take,source,draft,assignment) in takes)
                {
                    if (ids.Contains(assignment) && take.AssignedWritingId == assignment) take.AssignedWritingId = null;
                    if (ids.Contains(source) && take.WritingId == source) take.WritingId = null;
                    if (ids.Contains(draft) && take.DraftWritingId == draft) take.DraftWritingId = null;
                }
                throw;
            }
        }
    }
}
