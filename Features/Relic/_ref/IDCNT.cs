using System;

[Serializable]
public struct IDCNT(int _id, int _count)
{
	public int id = _id;

	public int count = _count;
}
