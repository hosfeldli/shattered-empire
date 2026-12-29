using UnityEditor;
using UnityEngine;

namespace SE.EditorTools
{
    sealed class RecordedAudioImport : AssetPostprocessor
    {
        void OnPreprocessAudio()
        {
            if (!assetPath.Contains("/Audio/Recorded/") && !assetPath.Contains("/Audio/Score/")) return;   // fb/music: + the generated score
            var importer = (AudioImporter)assetImporter;
            bool music = assetPath.Contains("music_") || assetPath.Contains("/Audio/Score/");
            bool ambience = assetPath.Contains("amb_") || assetPath.Contains("blight_swarm_");   // long loops stream
            bool engine = assetPath.Contains("engine_");
            // Spatial clips were already converted to mono by the edit pipeline. A second
            // mono conversion would normalize them and undo the intentional headroom.
            importer.forceToMono = false;
            importer.loadInBackground = music || ambience;
            var settings = importer.defaultSampleSettings;
            settings.preloadAudioData = !music && !ambience;
            settings.loadType = music || ambience ? AudioClipLoadType.Streaming : engine ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = music ? .75f : .85f;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            importer.defaultSampleSettings = settings;
        }
        public override uint GetVersion() => 3;
    }
}
