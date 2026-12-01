using GPR202_A3.Debugging;
using GPR202_A3.Utilities;
using OpenTK.Audio.OpenAL;

namespace GPR202_A3.Loading
{
    /// <summary>
    /// Reads .wav files into raw samples OpenAL can play. A .wav is a RIFF file: a short header, then "chunks"
    /// that each start with a 4-letter ID and their size. Only two matter here: "fmt " (channels, sample rate,
    /// bits per sample) and "data" (the samples). Any others (like Audacity's "LIST" info) are skipped.
    /// Only 16-bit PCM is supported, which is what Audacity exports by default.
    /// </summary>
    internal static class WavLoader
    {
        #region Constants
        // The file starts "RIFF", the file size, then "WAVE"
        private const string RIFFID = "RIFF";
        private const string WAVEID = "WAVE";
        private const int RIFFHEADERSIZE = 12;

        // Every chunk starts with its 4-letter ID and its size (4 bytes)
        private const string FORMATCHUNK = "fmt ";
        private const string DATACHUNK = "data";
        private const int CHUNKHEADERSIZE = 8;
        private const int IDLENGTH = 4;

        // The "fmt " chunk needs at least: format, channels, sample rate, byte rate, block align, bits per sample
        private const int MINFORMATSIZE = 16;

        // Format codes: plain PCM, or "extensible" (still PCM here; some exporters use it)
        private const int FORMATPCM = 1;
        private const int FORMATEXTENSIBLE = 0xFFFE;

        // What's supported
        private const int SUPPORTEDBITS = 16;
        private const int MONO = 1;
        private const int STEREO = 2;
        #endregion

        #region Public API
        /// <summary>
        /// Loads a .wav file.
        /// </summary>
        /// <param name="file">The file, relative to the Resource folder.</param>
        /// <returns>Whether it loaded, and if so the samples, their OpenAL format and the sample rate.</returns>
        public static (bool Loaded, byte[] Data, ALFormat Format, int SampleRate) Load(string file)
        {
            var failed = (false, Array.Empty<byte>(), ALFormat.Mono16, 0);

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(AssetPaths.Resource(file));
            }
            catch (IOException e)
            {
                Log.Error($"{file}: couldn't read it ({e.Message})");
                return failed;
            }

            if (bytes.Length < RIFFHEADERSIZE || ReadId(bytes, 0) != RIFFID || ReadId(bytes, IDLENGTH * 2) != WAVEID)
            {
                Log.Error($"{file}: not a .wav file");
                return failed;
            }

            int channels = 0;
            int sampleRate = 0;
            int bits = 0;
            int format = 0;
            byte[]? data = null;

            // Walk the chunks after the header
            int position = RIFFHEADERSIZE;
            while (position + CHUNKHEADERSIZE <= bytes.Length)
            {
                string id = ReadId(bytes, position);
                int size = BitConverter.ToInt32(bytes, position + IDLENGTH);
                int start = position + CHUNKHEADERSIZE;

                // A chunk can't run past the end of the file
                size = Math.Min(size, bytes.Length - start);

                if (id == FORMATCHUNK && size >= MINFORMATSIZE)
                {
                    format = BitConverter.ToUInt16(bytes, start);
                    channels = BitConverter.ToUInt16(bytes, start + 2);
                    sampleRate = BitConverter.ToInt32(bytes, start + 4);
                    bits = BitConverter.ToUInt16(bytes, start + 14);
                }
                else if (id == DATACHUNK)
                {
                    data = new byte[size];
                    Array.Copy(bytes, start, data, 0, size);
                }

                // Chunks are padded to an even number of bytes
                position = start + size + (size & 1);
            }

            if (data == null || sampleRate == 0)
            {
                Log.Error($"{file}: missing its format or data");
                return failed;
            }

            if ((format != FORMATPCM && format != FORMATEXTENSIBLE) || bits != SUPPORTEDBITS ||
                (channels != MONO && channels != STEREO))
            {
                Log.Warning($"{file}: only 16-bit PCM mono or stereo is supported " +
                            $"(this is format {format}, {bits}-bit, {channels} channels)");
                return failed;
            }

            ALFormat alFormat = channels == MONO ? ALFormat.Mono16 : ALFormat.Stereo16;
            return (true, data, alFormat, sampleRate);
        }
        #endregion

        #region Helper Methods
        /// <summary>
        /// The 4-letter ID at a position in the file.
        /// </summary>
        private static string ReadId(byte[] bytes, int position) =>
            System.Text.Encoding.ASCII.GetString(bytes, position, IDLENGTH);
        #endregion
    }
}
