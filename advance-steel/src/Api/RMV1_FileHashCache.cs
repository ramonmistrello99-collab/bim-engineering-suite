using System;
using System.Diagnostics;
using System.IO;

namespace RMV1
{
    // Idle observations may reuse a saved-file hash. Requests must force a fresh
    // read; metadata alone is never authorization to change the model.
    public sealed class FileHashCache
    {
        readonly Func<string,string> hash;
        readonly Func<long> clock;
        readonly long lifetime;
        string path,value;
        long length,modified,created,checkedAt;
        public long FullReads {get;private set;}
        public long CacheHits {get;private set;}
        public long BytesRead {get;private set;}
        public double LastReadMilliseconds {get;private set;}
        public DateTime LastCheckedUtc {get;private set;}
        public FileHashCache(Func<string,string> reader,long lifetimeMilliseconds=30000,Func<long> monotonicClock=null)
        {
            hash=reader??throw new ArgumentNullException(nameof(reader));
            if(lifetimeMilliseconds<=0)throw new ArgumentOutOfRangeException(nameof(lifetimeMilliseconds));
            lifetime=lifetimeMilliseconds;clock=monotonicClock??(()=>Environment.TickCount64);
        }
        static (long length,long modified,long created) Stamp(string file)
        {
            var info=new FileInfo(file);info.Refresh();
            if(!info.Exists)throw new FileNotFoundException("Arquivo não encontrado para conferência.",file);
            return (info.Length,info.LastWriteTimeUtc.Ticks,info.CreationTimeUtc.Ticks);
        }
        public string Read(string file,bool force=false)
        {
            string full=Path.GetFullPath(file);
            try
            {
                var stamp=Stamp(full);long now=clock();
                if(!force&&value!=null&&string.Equals(path,full,StringComparison.OrdinalIgnoreCase)&&
                   stamp==(length,modified,created)&&now>=checkedAt&&now-checkedAt<lifetime)
                {CacheHits++;return value;}
                var watch=Stopwatch.StartNew();string result=hash(full);
                FullReads++;BytesRead+=stamp.length;LastReadMilliseconds=watch.Elapsed.TotalMilliseconds;
                if(stamp!=Stamp(full))throw new IOException("O arquivo mudou durante a conferência. Aguarde o salvamento e tente novamente.");
                if(string.IsNullOrEmpty(result))throw new IOException("A conferência do arquivo não retornou um hash.");
                path=full;value=result;length=stamp.length;modified=stamp.modified;created=stamp.created;
                checkedAt=clock();LastCheckedUtc=DateTime.UtcNow;return result;
            }
            catch{value=null;throw;}
        }
    }
}
