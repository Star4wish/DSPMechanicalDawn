using System;
using System.IO;
using UnityEngine;

public struct EntityData
{
	public int id;

	public short protoId;

	public short modelIndex;

	public Vector3 pos;

	public Quaternion rot;

	public float tilt;

	public float alt;

	public byte stateFlags;

	public SimpleHash simpleHash;

	public int hashAddress;

	public int beltId;

	public int splitterId;

	public int monitorId;

	public int storageId;

	public int tankId;

	public int minerId;

	public int inserterId;

	public int assemblerId;

	public int fractionatorId;

	public int ejectorId;

	public int siloId;

	public int labId;

	public int stationId;

	public int dispenserId;

	public int turretId;

	public int beaconId;

	public int fieldGenId;

	public int battleBaseId;

	public int constructionModuleId;

	public int combatModuleId;

	public int powerNodeId;

	public int powerGenId;

	public int powerConId;

	public int powerAccId;

	public int powerExcId;

	public int speakerId;

	public int warningId;

	public int combatStatId;

	public int constructStatId;

	public int spraycoaterId;

	public int pilerId;

	public int extraInfoId;

	public int markerId;

	public int modelId;

	public int mmblockId;

	public int colliderId;

	public int audioId;

	public bool localized
	{
		get
		{
			return (stateFlags & 0x80) != 0;
		}
		set
		{
			stateFlags = (value ? ((byte)((stateFlags & 0x7F) | 0x80)) : ((byte)(stateFlags & 0x7F)));
		}
	}

	public bool ignoreRepairWarning
	{
		get
		{
			return (stateFlags & 0x40) != 0;
		}
		set
		{
			stateFlags = (value ? ((byte)((stateFlags & 0xBF) | 0x40)) : ((byte)(stateFlags & 0xBF)));
		}
	}

	public void SetNull()
	{
		id = 0;
		protoId = 0;
		modelIndex = 0;
		pos.x = 0f;
		pos.y = 0f;
		pos.z = 0f;
		rot.x = 0f;
		rot.y = 0f;
		rot.z = 0f;
		rot.w = 1f;
		tilt = 0f;
		alt = 0f;
		beltId = 0;
		splitterId = 0;
		monitorId = 0;
		storageId = 0;
		tankId = 0;
		minerId = 0;
		inserterId = 0;
		assemblerId = 0;
		fractionatorId = 0;
		ejectorId = 0;
		siloId = 0;
		labId = 0;
		stationId = 0;
		dispenserId = 0;
		turretId = 0;
		beaconId = 0;
		fieldGenId = 0;
		battleBaseId = 0;
		constructionModuleId = 0;
		combatModuleId = 0;
		powerNodeId = 0;
		powerGenId = 0;
		powerConId = 0;
		powerAccId = 0;
		powerExcId = 0;
		speakerId = 0;
		warningId = 0;
		combatStatId = 0;
		constructStatId = 0;
		spraycoaterId = 0;
		pilerId = 0;
		extraInfoId = 0;
		markerId = 0;
		simpleHash.SetEmpty();
		hashAddress = 0;
		modelId = 0;
		mmblockId = 0;
		colliderId = 0;
		audioId = 0;
	}

	private bool WriteCId(BinaryWriter w, int cid, ref int sum)
	{
		sum -= cid;
		if (cid > 0)
		{
			w.Write((byte)1);
			w.Write((byte)(cid & 0xFF));
			w.Write((byte)((cid >> 8) & 0xFF));
			w.Write((byte)((cid >> 16) & 0xFF));
		}
		else
		{
			w.Write((byte)0);
		}
		return sum > 0;
	}

	private bool ReadCId(BinaryReader r, ref int cid, ref int sum)
	{
		cid = 0;
		if (r.ReadByte() == 0)
		{
			return true;
		}
		int num = r.ReadByte();
		int num2 = r.ReadByte();
		int num3 = r.ReadByte();
		cid = num | (num2 << 8) | (num3 << 16);
		sum -= cid;
		return sum > 0;
	}

	public void Export(Stream s, BinaryWriter w)
	{
		w.Write((byte)12);
		w.Write(id);
		if (id > 0)
		{
			UnsafeIO.Write(s, ref this, 4, 32);
			w.Write(tilt);
			w.Write(stateFlags);
			w.Write(simpleHash.bits);
			w.Write(hashAddress);
			int sum = beltId + powerConId + inserterId + assemblerId + labId + powerNodeId + powerGenId + combatStatId + constructStatId + fractionatorId + storageId + tankId + splitterId + ejectorId + minerId + siloId + stationId + dispenserId + turretId + beaconId + fieldGenId + battleBaseId + constructionModuleId + combatModuleId + powerAccId + powerExcId + warningId + monitorId + speakerId + spraycoaterId + pilerId + extraInfoId + markerId;
			w.Write(sum);
			if (sum > 0 && WriteCId(w, beltId, ref sum) && WriteCId(w, powerConId, ref sum) && WriteCId(w, inserterId, ref sum) && WriteCId(w, assemblerId, ref sum) && WriteCId(w, labId, ref sum) && WriteCId(w, powerNodeId, ref sum) && WriteCId(w, powerGenId, ref sum) && WriteCId(w, combatStatId, ref sum) && WriteCId(w, constructStatId, ref sum) && WriteCId(w, fractionatorId, ref sum) && WriteCId(w, storageId, ref sum) && WriteCId(w, tankId, ref sum) && WriteCId(w, splitterId, ref sum) && WriteCId(w, ejectorId, ref sum) && WriteCId(w, minerId, ref sum) && WriteCId(w, siloId, ref sum) && WriteCId(w, stationId, ref sum) && WriteCId(w, dispenserId, ref sum) && WriteCId(w, turretId, ref sum) && WriteCId(w, beaconId, ref sum) && WriteCId(w, fieldGenId, ref sum) && WriteCId(w, battleBaseId, ref sum) && WriteCId(w, constructionModuleId, ref sum) && WriteCId(w, combatModuleId, ref sum) && WriteCId(w, powerAccId, ref sum) && WriteCId(w, powerExcId, ref sum) && WriteCId(w, warningId, ref sum) && WriteCId(w, monitorId, ref sum) && WriteCId(w, speakerId, ref sum) && WriteCId(w, spraycoaterId, ref sum) && WriteCId(w, pilerId, ref sum) && WriteCId(w, extraInfoId, ref sum))
			{
				WriteCId(w, markerId, ref sum);
			}
		}
	}

	public void Import(Stream s, BinaryReader r)
	{
		byte b = r.ReadByte();
		if (b == 0)
		{
			id = r.ReadInt32();
			protoId = r.ReadInt16();
			modelIndex = r.ReadInt16();
			pos.x = r.ReadSingle();
			pos.y = r.ReadSingle();
			pos.z = r.ReadSingle();
			rot.x = r.ReadSingle();
			rot.y = r.ReadSingle();
			rot.z = r.ReadSingle();
			rot.w = r.ReadSingle();
			alt = (float)Math.Sqrt(pos.x * pos.x + pos.y * pos.y + pos.z * pos.z);
			tilt = 0f;
			localized = true;
			beltId = r.ReadInt32();
			splitterId = r.ReadInt32();
			storageId = r.ReadInt32();
			tankId = r.ReadInt32();
			minerId = r.ReadInt32();
			inserterId = r.ReadInt32();
			assemblerId = r.ReadInt32();
			fractionatorId = r.ReadInt32();
			ejectorId = r.ReadInt32();
			siloId = r.ReadInt32();
			labId = r.ReadInt32();
			stationId = r.ReadInt32();
			powerNodeId = r.ReadInt32();
			powerGenId = r.ReadInt32();
			powerConId = r.ReadInt32();
			powerAccId = r.ReadInt32();
			powerExcId = r.ReadInt32();
			r.ReadInt32();
			return;
		}
		id = r.ReadInt32();
		if (id > 0)
		{
			UnsafeIO.Read(s, ref this, 4, 32);
			alt = (float)Math.Sqrt(pos.x * pos.x + pos.y * pos.y + pos.z * pos.z);
			if (b >= 10)
			{
				tilt = r.ReadSingle();
			}
			else
			{
				tilt = 0f;
			}
			if (b >= 11)
			{
				stateFlags = r.ReadByte();
			}
			else if (b >= 8)
			{
				localized = r.ReadBoolean();
			}
			else
			{
				localized = true;
			}
			if (b >= 7)
			{
				simpleHash.bits = r.ReadUInt32();
				hashAddress = r.ReadInt32();
			}
			int sum = r.ReadInt32();
			if (sum > 0 && ReadCId(r, ref beltId, ref sum) && ReadCId(r, ref powerConId, ref sum) && ReadCId(r, ref inserterId, ref sum) && ReadCId(r, ref assemblerId, ref sum) && ReadCId(r, ref labId, ref sum) && ReadCId(r, ref powerNodeId, ref sum) && ReadCId(r, ref powerGenId, ref sum) && (b < 7 || ReadCId(r, ref combatStatId, ref sum)) && (b < 9 || ReadCId(r, ref constructStatId, ref sum)) && ReadCId(r, ref fractionatorId, ref sum) && ReadCId(r, ref storageId, ref sum) && ReadCId(r, ref tankId, ref sum) && ReadCId(r, ref splitterId, ref sum) && ReadCId(r, ref ejectorId, ref sum) && ReadCId(r, ref minerId, ref sum) && ReadCId(r, ref siloId, ref sum) && ReadCId(r, ref stationId, ref sum) && (b < 6 || ReadCId(r, ref dispenserId, ref sum)) && (b < 7 || ReadCId(r, ref turretId, ref sum)) && (b < 7 || ReadCId(r, ref beaconId, ref sum)) && (b < 7 || ReadCId(r, ref fieldGenId, ref sum)) && (b < 7 || ReadCId(r, ref battleBaseId, ref sum)) && (b < 7 || ReadCId(r, ref constructionModuleId, ref sum)) && (b < 7 || ReadCId(r, ref combatModuleId, ref sum)) && ReadCId(r, ref powerAccId, ref sum) && ReadCId(r, ref powerExcId, ref sum) && (b < 4 || ReadCId(r, ref warningId, ref sum)) && (b < 2 || ReadCId(r, ref monitorId, ref sum)) && (b < 3 || ReadCId(r, ref speakerId, ref sum)) && (b < 5 || (ReadCId(r, ref spraycoaterId, ref sum) && ReadCId(r, ref pilerId, ref sum))) && (b < 7 || ReadCId(r, ref extraInfoId, ref sum)) && b >= 12)
			{
				ReadCId(r, ref markerId, ref sum);
			}
		}
	}
}
