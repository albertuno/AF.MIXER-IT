using AF.Mixer.Model;

namespace AF.Mixer.ViewModels;

public sealed partial class MainViewModel
{
    private static void MaterializeProjectChordFollowers(ProjectDocument project)
    {
        foreach (TrackDefinition track in project.Tracks.Where(ChordFollow.IsEnabled))
        {
            foreach (MidiClipDefinition clip in track.Clips.Where(clip => !clip.ChordFollowMaterialized))
            {
                ChordFollow.ApplyEditableChords(project, track, clip, project.ChordTrack, null);
            }
        }
    }

    private void RefreshChordFollowers()
    {
        foreach (TrackViewModel track in Tracks.Where(track => ChordFollow.IsEnabled(track.Runtime.Definition)))
        {
            MakeLiveNow(track);
            track.RebuildNotePlayback();
        }
    }
}
