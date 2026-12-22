using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using DnoCoop.Core;
using DnoCoop.Transport;

namespace DnoCoop.Il2Cpp
{
    // One pass over the six local lobby inputs. Keep the existing handshake
    // byte-for-byte. File names, directories and player settings never enter
    // the room fingerprint or the per-map session manifest.
    internal sealed class NativeBuild
    {
        internal readonly string Fingerprint,GameHash,AdapterHash;
        static readonly Lazy<string> schema=new Lazy<string>(Schema);

        static string Hex(byte[] digest)
        {
            return BitConverter.ToString(digest).Replace("-","");
        }

        internal NativeBuild(IList<string> paths)
        {
            if(paths==null || paths.Count!=6)throw new InvalidDataException("Incomplete lobby build");
            using(var sha=SHA256.Create())
            {
                byte[] hashes=new byte[6*32];
                for(int i=0;i<6;++i)
                {
                    using(var input=File.OpenRead(paths[i]))
                    {
                        if(input.Length==0)throw new InvalidDataException("Empty lobby build input");
                        Buffer.BlockCopy(sha.ComputeHash(input),0,hashes,i*32,32);
                    }
                }
                GameHash=Hex(sha.ComputeHash(hashes,0,64));
                AdapterHash=Hex(sha.ComputeHash(hashes,64,128));
                Fingerprint=Hex(sha.ComputeHash(hashes));
            }
        }

        // Canonical keyed record layout. This identifies the local reader's
        // table, never a claim that an arbitrary received payload is valid.
        static string Schema()
        {
            using(var stream=new MemoryStream())
            using(var writer=new BinaryWriter(stream,Encoding.UTF8,true))
            using(var sha=SHA256.Create())
            {
                writer.Write("DnoCoop.Il2Cpp.WorldContract/1");
                writer.Write(WorldContract.Root.Id);
                writer.Write(WorldContract.Count);
                for(int i=0;i<WorldContract.Count;++i)
                {
                    var node=WorldContract.Get(i);
                    writer.Write(node.Id);
                    writer.Write(node.Assembly);
                    writer.Write(node.Name);
                    writer.Write((int)node.Kind);
                    writer.Write(node.IsClass);
                    writer.Write(node.Element==null?-1:node.Element.Id);
                    writer.Write(node.Formatter);
                    writer.Write(node.Count);
                    for(int j=0;j<node.Count;++j)
                    {
                        var field=node[j];
                        writer.Write(field.Key);
                        writer.Write(field.Name);
                        writer.Write(field.Type.Id);
                        writer.Write(field.Attributes);
                    }
                }
                writer.Flush();
                stream.Position=0;
                return Hex(sha.ComputeHash(stream));
            }
        }

        internal SessionManifest ForMap(string localContentHash)
        {
            LobbyWire.CheckHash(localContentHash);
            if(localContentHash==new string('0',64))throw new InvalidDataException("Missing catalog identity");
            return new SessionManifest {GameHash=GameHash,AdapterHash=AdapterHash,
                SchemaHash=schema.Value,ContentHash=localContentHash};
        }
    }
}
