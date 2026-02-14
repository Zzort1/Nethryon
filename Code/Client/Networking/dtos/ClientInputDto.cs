using Unity.Collections;
using Unity.Netcode;

public struct ClientInputDto : INetworkSerializable
{
    public float MoveX;
    public float MoveY;
    public bool CastPrimary;
    public bool CastSecondary;

    // This lets NGO serialize/deserialize it directly.
    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref MoveX);
        serializer.SerializeValue(ref MoveY);
        serializer.SerializeValue(ref CastPrimary);
        serializer.SerializeValue(ref CastSecondary);
    }
}
