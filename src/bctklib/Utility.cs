// Copyright (C) 2015-2026 The Neo Project.
//
// Utility.cs file belongs to neo-express project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or https://opensource.org/license/MIT for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography.MPTTrie;
using Neo.Extensions;
using Neo.IO;
using Neo.SmartContract;
using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using static Neo.BlockchainToolkit.Constants;

namespace Neo.BlockchainToolkit
{
    public static class Utility
    {

        public static bool TryParseRpcUri(string value, [NotNullWhen(true)] out Uri? uri)
        {
            if (value.Equals("mainnet", StringComparison.OrdinalIgnoreCase))
            {
                uri = new Uri(MAINNET_RPC_ENDPOINTS[0]);
                return true;
            }

            if (value.Equals("testnet", StringComparison.OrdinalIgnoreCase))
            {
                uri = new Uri(TESTNET_RPC_ENDPOINTS[0]);
                return true;
            }

            return Uri.TryCreate(value, UriKind.Absolute, out uri)
                && uri is not null
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }

        public static (StorageKey key, byte[] value) VerifyProof(UInt256 rootHash, byte[]? proof)
        {
            ArgumentNullException.ThrowIfNull(proof);

            var proofs = new HashSet<byte[]>();

            // The proof bytes arrive from untrusted sources (remote state service
            // RPC responses), so normalize malformed input exceptions into this
            // method's existing "Verification failed" contract instead of letting
            // raw EndOfStreamException (truncated stream) or the MPTTrie library's
            // "Internal error" InvalidOperationException escape.
            try
            {
                using MemoryStream stream = new(proof, false);
                using BinaryReader reader = new(stream, Neo.Utility.StrictUTF8);

                var keyBuffer = reader.ReadVarBytes(Node.MaxKeyLength);

                var count = reader.ReadVarInt();
                for (ulong i = 0; i < count; i++)
                {
                    proofs.Add(reader.ReadVarBytes());
                }

                var value = Trie.VerifyProof(rootHash, keyBuffer, proofs);
                if (value is null)
                    throw new InvalidOperationException("Proof verification returned no value");

                // Note, StorageKey.Deserialized was removed in Neo 3.3.0
                //       so VerifyProof has to deserialize StorageKey directly
                //       https://github.com/neo-project/neo/issues/2765
                var key = new StorageKey()
                {
                    Id = BinaryPrimitives.ReadInt32LittleEndian(keyBuffer),
                    Key = keyBuffer.AsMemory(4)
                };
                return (key, value);
            }
            catch (Exception ex)
            {
                throw new Exception("Verification failed", ex);
            }
        }

        public static byte[] VerifyProof(UInt256 rootHash, byte[]? proof, int contractId, ReadOnlySpan<byte> expectedKey)
        {
            var (storageKey, value) = VerifyProof(rootHash, proof);
            if (storageKey.Id != contractId || !storageKey.Key.Span.SequenceEqual(expectedKey))
                throw new InvalidOperationException("Incorrect StorageKey");
            return value;
        }
    }
}
