// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.FileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

// IPA Cores.NET
//
// Copyright (c) 2018- IPA CyberLab.
// Copyright (c) 2003-2018 Daiyuu Nobori.
// Copyright (c) 2013-2018 SoftEther VPN Project, University of Tsukuba, Japan.
// All Rights Reserved.
//
// License: The Apache License, Version 2.0
// https://www.apache.org/licenses/LICENSE-2.0
//
// THIS SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.
//
// THIS SOFTWARE IS DEVELOPED IN JAPAN, AND DISTRIBUTED FROM JAPAN, UNDER
// JAPANESE LAWS. YOU MUST AGREE IN ADVANCE TO USE, COPY, MODIFY, MERGE, PUBLISH,
// DISTRIBUTE, SUBLICENSE, AND/OR SELL COPIES OF THIS SOFTWARE, THAT ANY
// JURIDICAL DISPUTES WHICH ARE CONCERNED TO THIS SOFTWARE OR ITS CONTENTS,
// AGAINST US (IPA CYBERLAB, DAIYUU NOBORI, SOFTETHER VPN PROJECT OR OTHER
// SUPPLIERS), OR ANY JURIDICAL DISPUTES AGAINST US WHICH ARE CAUSED BY ANY KIND
// OF USING, COPYING, MODIFYING, MERGING, PUBLISHING, DISTRIBUTING, SUBLICENSING,
// AND/OR SELLING COPIES OF THIS SOFTWARE SHALL BE REGARDED AS BE CONSTRUED AND
// CONTROLLED BY JAPANESE LAWS, AND YOU MUST FURTHER CONSENT TO EXCLUSIVE
// JURISDICTION AND VENUE IN THE COURTS SITTING IN TOKYO, JAPAN. YOU MUST WAIVE
// ALL DEFENSES OF LACK OF PERSONAL JURISDICTION AND FORUM NON CONVENIENS.
// PROCESS MAY BE SERVED ON EITHER PARTY IN THE MANNER AUTHORIZED BY APPLICABLE
// LAW OR COURT RULE.

using System;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Basic.Legacy;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;
using System.Diagnostics.CodeAnalysis;
namespace VehicleVision.Internal.Cores.Basic;
public class IPAddr : IComparable<IPAddr>, IEquatable<IPAddr>
{
    [Obsolete("Hotate InetDb のデシリアライズのために残しているが、使用してはなりません")]
    public IPAddr()
    {
    }

    protected IPAddr(byte[] bytes, AddressFamily family, long scopeId = 0)
    {
        int size = family == AddressFamily.InterNetwork ? 4 : 16;
        if (bytes.Length != size) throw new ArgumentException("Address length does not match its family.", nameof(bytes));
        Bytes = bytes;
        Size = size;
        AddressFamily = family;
        ScopeId = scopeId;
    }

    public byte[] Bytes = null!;
    public int Size;
    public AddressFamily AddressFamily;
    public long ScopeId = 0;

    public virtual byte[] GetBytes()
    {
        return Bytes;
    }

    public virtual BigNumber GetBigNumber()
    {
        return FullRoute.ByteToBigNumber(this.Bytes, this.AddressFamily);
    }

    public virtual IPAddress GetIPAddress()
    {
        if (this.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return new IPAddress(this.Bytes, this.ScopeId);
        }
        else
        {
            return new IPAddress(this.Bytes);
        }
    }

    public override string ToString()
    {
        return this.GetIPAddress().ToString();
    }

    public virtual string GetZeroPaddingFullString()
    {
        throw new NotImplementedException();
    }

    public virtual string GetBinaryString()
    {
        byte[] tmp = this.GetBytes();

        StringBuilder sb = new StringBuilder();

        foreach (byte b in tmp)
        {
            string str = Convert.ToString((uint)b, 2);

            if (str.Length <= 7)
            {
                str = Str.MakeCharArray('0', 8 - str.Length) + str;
            }

            sb.Append(str);
        }

        return sb.ToString();
    }

    public virtual byte[] GetBinaryBytes()
    {
        byte[] tmp = this.GetBytes();
        byte[] ret = new byte[this.Size * 8];
        int c = 0;

        foreach (byte b in tmp)
        {
            int i;
            for (i = 7; i >= 0; i--)
            {
                ret[c++] = (byte)((((b >> i) & 0x01) == 0) ? 0 : 1);
            }
        }

        return ret;
    }

    public virtual IPAddr Add(int i)
    {
        throw new NotImplementedException();
    }

    public static byte[] PadBytes(byte[] b, int size)
    {
        if (size <= 0 || b.Length >= size)
        {
            return b;
        }

        int padsize = size - b.Length;
        byte[] ret = new byte[size];
        Util.CopyByte(ret, padsize, b, 0, b.Length);

        return ret;
    }

    public static IPAddr GetMinValue(AddressFamily f)
    {
        if (f == AddressFamily.InterNetwork)
        {
            return new IPv4Addr(new byte[] { 0x00, 0x00, 0x00, 0x00, });
        }
        else if (f == AddressFamily.InterNetworkV6)
        {
            return new IPv6Addr(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, });
        }
        else
        {
            throw new ApplicationException("Invalid AddressFamily.");
        }
    }

    public static IPAddr GetMaxValue(AddressFamily f)
    {
        if (f == AddressFamily.InterNetwork)
        {
            return new IPv4Addr(new byte[] { 0xff, 0xff, 0xff, 0xff, });
        }
        else if (f == AddressFamily.InterNetworkV6)
        {
            return new IPv6Addr(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, });
        }
        else
        {
            throw new ApplicationException("Invalid AddressFamily.");
        }
    }

    public static IPAddr FromBinaryString(string str)
    {
        if (str.Length != 32 && str.Length != 128)
        {
            throw new ApplicationException("Invalid binary string.");
        }

        byte[] a = new byte[str.Length / 8];

        int i;
        int n = 0;
        for (i = 0; i < str.Length; i += 8)
        {
            a[n++] = Convert.ToByte(str.Substring(i, 8), 2);
        }

        return FromBytes(a);
    }

    public static IPAddr FromString(string str)
    {
        IPAddress a = IPAddress.Parse(str);

        if (a.AddressFamily == AddressFamily.InterNetwork)
        {
            return new IPv4Addr(a);
        }
        else if (a.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return new IPv6Addr(a);
        }
        else
        {
            throw new ApplicationException("Not an IP address.");
        }
    }

    public static IPAddr FromAddress(IPAddress address)
    {
        return FromBytes(address.GetAddressBytes(), address._ScopeIdSafe());
    }

    public static IPAddr FromBytes(byte[] b, long scopeId = 0)
    {
        if (b.Length == 4)
        {
            return new IPv4Addr(b);
        }
        else if (b.Length == 16)
        {
            return new IPv6Addr(b, scopeId);
        }
        else
        {
            throw new ApplicationException("Not an IP address.");
        }
    }

    public int CompareTo(IPAddr? other)
    {
        return Util.MemCompare(this.Bytes, other!.Bytes);
    }

    public bool Equals(IPAddr? other)
    {
        return Util.MemEquals(this.Bytes, other!.Bytes);
    }

    public static int GetAddressSizeFromAddressFamily(AddressFamily family)
    {
        switch (family)
        {
            case AddressFamily.InterNetwork:
                return 4;
            case AddressFamily.InterNetworkV6:
                return 16;
        }

        throw new ApplicationException("invalid family");
    }

    int hashcode_cache = 0;
    bool hashcode_flag = false;
    public override int GetHashCode()
    {
        if (hashcode_flag == false)
        {
            int tmp = 0;
            if (this.Size == 4)
            {
                tmp = BitConverter.ToInt32(this.Bytes, 0);
            }
            else if (this.Size == 16)
            {
                tmp = 0;

                tmp ^= BitConverter.ToInt32(this.Bytes, 0);
                tmp ^= BitConverter.ToInt32(this.Bytes, 4);
                tmp ^= BitConverter.ToInt32(this.Bytes, 8);
                tmp ^= BitConverter.ToInt32(this.Bytes, 12);
            }

            hashcode_cache = tmp;

            hashcode_flag = true;
        }

        return hashcode_cache;
    }

    public static bool operator >(IPAddr a, IPAddr b)
    {
        if (object.ReferenceEquals(a, b)) return false;
        if ((object)a == null || (object)b == null) return false;
        return a.CompareTo(b) > 0;
    }

    public static bool operator <(IPAddr a, IPAddr b)
    {
        if (object.ReferenceEquals(a, b)) return false;
        if ((object)a == null || (object)b == null) return false;
        return a.CompareTo(b) < 0;
    }

    public static bool operator >=(IPAddr a, IPAddr b)
    {
        if (object.ReferenceEquals(a, b)) return false;
        if ((object)a == null || (object)b == null) return false;
        return a.CompareTo(b) <= 0;
    }

    public static bool operator <=(IPAddr a, IPAddr b)
    {
        if (object.ReferenceEquals(a, b)) return false;
        if (a == null || b == null) return false;
        return a.CompareTo(b) >= 0;
    }
}

public class IPv4Addr : IPAddr
{
    public IPv4Addr(IPAddress a) : this(a.GetAddressBytes()) { }

    public IPv4Addr(byte[] b) : base(b, AddressFamily.InterNetwork) { }

    public IPv4Addr(string str) : this(IPUtil.StrToIP(str)!) { }

    public override IPAddr Add(int i)
    {
        BigNumber b1 = this.GetBigNumber();

        b1 += i;

        if (b1 < 0)
        {
            b1 = 0;
        }
        if (b1 > 0xffffffffUL)
        {
            b1 = 0xffffffffUL;
        }

        byte[] tmp = FullRoute.BigNumberToByte(b1, AddressFamily.InterNetwork);
        return new IPv4Addr(IPAddr.PadBytes(tmp, 4));
    }

    public override string GetZeroPaddingFullString()
    {
        return $"{Bytes[0]:D3}.{Bytes[1]:D3}.{Bytes[2]:D3}.{Bytes[3]:D3}";
    }
}

public class IPv6Addr : IPAddr
{
    readonly static BigNumber max_ipv6;

    static IPv6Addr()
    {
        BigNumber a = new BigNumber(0x100000000UL);
        BigNumber b;

        b = a * a * a * a;

        b -= 1;

        max_ipv6 = b;
    }

    public IPv6Addr(IPAddress a) : this(a.GetAddressBytes(), a._ScopeIdSafe()) { }

    public IPv6Addr(byte[] b, long scopeId = 0) : base(b, AddressFamily.InterNetworkV6, scopeId) { }

    public IPv6Addr(string str) : this(IPUtil.StrToIP(str)!) { }

    public override IPAddr Add(int i)
    {
        BigNumber b1 = this.GetBigNumber();

        //byte[] a1 = FullRoute.BigIntToByte(b1, AddressFamily.InterNetworkV6);

        b1 += i;

        //byte[] a2 = FullRoute.BigIntToByte(b1, AddressFamily.InterNetworkV6);

        if (b1 < 0)
        {
            b1 = 0;
        }
        if (b1 > max_ipv6)
        {
            b1 = max_ipv6;
        }

        byte[] tmp = FullRoute.BigNumberToByte(b1, AddressFamily.InterNetworkV6);
        return new IPv6Addr(tmp, this.ScopeId);
    }

    public override string GetZeroPaddingFullString()
    {
        return $"{Bytes[0]:X2}{Bytes[1]:X2}:{Bytes[2]:X2}{Bytes[3]:X2}:" +
            $"{Bytes[4]:X2}{Bytes[5]:X2}:{Bytes[6]:X2}{Bytes[7]:X2}:" +
            $"{Bytes[8]:X2}{Bytes[9]:X2}:{Bytes[10]:X2}{Bytes[11]:X2}:" +
            $"{Bytes[12]:X2}{Bytes[13]:X2}:{Bytes[14]:X2}{Bytes[15]:X2}";
    }
}

public class FullRouteEntry : IComparable<FullRouteEntry>, IEquatable<FullRouteEntry>, IComparable
{
    public readonly IPAddr Address;
    public readonly int SubnetLength;
    public int[] AsPath;
    public int OriginAs;
    public string TagString = "";
    public object? TmpObject;
    int hash_code;

    public FullRouteEntry(Buf buf, int addressSize)
    {
        this.Address = IPAddr.FromBytes(buf.Read((uint)addressSize));
        this.SubnetLength = (int)buf.RawReadInt();
        int num_aspath = (int)buf.RawReadInt();
        int i;
        this.AsPath = new int[num_aspath];
        for (i = 0; i < num_aspath; i++)
        {
            this.AsPath[i] = (int)buf.RawReadInt();
        }
        this.OriginAs = (int)buf.RawReadInt();
        this.hash_code = (int)buf.RawReadInt();
    }

    public FullRouteEntry(IPAddr addr, int subnetLen, string asPathStr, object? tmpObject = null)
    {
        this.Address = addr;
        this.SubnetLength = subnetLen;

        if (this.SubnetLength > FullRoute.GetMaxSubnetSize(addr.AddressFamily))
        {
            throw new ApplicationException("subnet_len is too large.");
        }

        this.AsPath = FullRoute.ParseAsPath(asPathStr);

        if (this.AsPath.Length >= 1)
        {
            this.OriginAs = this.AsPath[this.AsPath.Length - 1];
        }

        byte[] addr_bytes = this.Address.GetBytes();

        if (addr_bytes.Length == 4)
        {
            hash_code = BitConverter.ToInt32(addr_bytes, 0);
            hash_code ^= SubnetLength;
        }
        else if (addr_bytes.Length == 16)
        {
            hash_code = 0;

            hash_code ^= BitConverter.ToInt32(addr_bytes, 0);
            hash_code ^= BitConverter.ToInt32(addr_bytes, 4);
            hash_code ^= BitConverter.ToInt32(addr_bytes, 8);
            hash_code ^= BitConverter.ToInt32(addr_bytes, 12);
            hash_code ^= SubnetLength;
        }
        else
        {
            throw new ApplicationException("addr_bytes.Length");
        }

        this.TmpObject = tmpObject;
    }

    public ulong NumIP
    {
        get
        {
            if (Address.AddressFamily == AddressFamily.InterNetwork)
            {
                return (ulong)(1UL << (32 - this.SubnetLength));
            }
            else
            {
                int v = 64 - this.SubnetLength;
                if (v < 0)
                {
                    v = 0;
                }
                return (ulong)(1UL << v);
            }
        }
    }

    public static FullRouteEntry Parse(string ipAndMask, string asPathStr, AddressFamily addressFamily)
    {
        int max_size = FullRoute.GetMaxSubnetSize(addressFamily);

        int i = ipAndMask.IndexOf('/');
        if (i == -1)
        {
            throw new ApplicationException("ip_and_mask format error.");
        }

        string str1 = ipAndMask.Substring(0, i);
        string str2 = ipAndMask.Substring(i + 1);

        int subnet_len = Str.StrToInt(str2);

        if (subnet_len < 0 || subnet_len > max_size)
        {
            throw new ApplicationException("invalid subnet len.");
        }

        IPAddress tmpa = IPAddress.Parse(str1);

        if (tmpa.AddressFamily != addressFamily)
        {
            throw new ApplicationException("ip address wrong format.");
        }

        tmpa = IPUtil.GetPrefixAddress(tmpa, (tmpa.AddressFamily == AddressFamily.InterNetwork ? IPUtil.IntToSubnetMask4(subnet_len) : IPUtil.IntToSubnetMask6(subnet_len)));

        IPAddr a = IPAddr.FromBytes(tmpa.GetAddressBytes());

        if (a.AddressFamily != addressFamily)
        {
            throw new ApplicationException("ip address wrong format.");
        }

        return new FullRouteEntry(a, subnet_len, asPathStr);
    }

    public override string ToString()
    {
        string ret = this.Address.ToString() + "/" + this.SubnetLength.ToString();

        foreach (int i in this.AsPath)
        {
            ret += " " + i.ToString();
        }

        return ret;
    }

    public override int GetHashCode()
    {
        return hash_code;
    }

    public int CompareTo(object? obj)
    {
        return Util.MemCompare(this.Address.GetBytes(), ((FullRouteEntry)obj!).Address.GetBytes());
    }

    int IComparable<FullRouteEntry>.CompareTo(FullRouteEntry? other)
    {
        return Util.MemCompare(this.Address.GetBytes(), other!.Address.GetBytes());
    }

    bool IEquatable<FullRouteEntry>.Equals(FullRouteEntry? other)
    {
        return Util.MemEquals(this.Address.GetBytes(), other!.Address.GetBytes());
    }

    public string GetBinaryString()
    {
        string str = this.Address.GetBinaryString();

        return str.Substring(0, this.SubnetLength);
    }

    public byte[] GetBinaryBytes()
    {
        return Util.CopyByte(this.Address.GetBinaryBytes(), 0, this.SubnetLength);
    }

    public bool Contains(IPAddr target)
    {
        string target_str = target.GetBinaryString();
        string subnet_str = this.GetBinaryString();

        return target_str.StartsWith(subnet_str);
    }

    public static int CompareBySubnetLength(FullRouteEntry x, FullRouteEntry y)
    {
        return x.SubnetLength.CompareTo(y.SubnetLength);
    }

    public void Dump(Buf buf)
    {
        buf.Write(this.Address.Bytes);
        buf.RawWriteInt((uint)this.SubnetLength);
        buf.RawWriteInt((uint)this.AsPath.Length);
        foreach (int a in this.AsPath)
        {
            buf.RawWriteInt((uint)a);
        }
        buf.RawWriteInt((uint)this.OriginAs);
        buf.RawWriteInt((uint)this.hash_code);
    }

    public string ToCsvLine()
    {
        StringBuilder sb = new StringBuilder();

        int i;
        for (i = 0; i < this.AsPath.Length; i++)
        {
            int asn = this.AsPath[i];

            sb.Append(asn.ToString());

            if (i != (this.AsPath.Length - 1))
            {
                sb.Append(" ");
            }
        }

        return this.Address.ToString() + "," + this.SubnetLength.ToString() + "," +
            "AS" + this.OriginAs.ToString() + "," + sb.ToString();
    }
}

public class FullRoute46<T>
{
    readonly FullRoute FullRoute4 = new FullRoute(AddressFamily.InterNetwork);
    readonly FullRoute FullRoute6 = new FullRoute(AddressFamily.InterNetworkV6);

    public int Count => FullRoute4.Count + FullRoute6.Count;

    public bool Insert(IPAddress network, int subnetLength, T data)
    {
        FullRoute table;

        switch (network.AddressFamily)
        {
            case AddressFamily.InterNetwork:
                table = this.FullRoute4;
                break;

            case AddressFamily.InterNetworkV6:
                table = this.FullRoute6;
                break;

            default:
                throw new CoresException("Invalid AddressFamily");
        }

        if (subnetLength < 0 || subnetLength > IPUtil.GetSubnetLenForAddressFamily(network.AddressFamily))
        {
            throw new CoresException($"Invalid subnetLength: {subnetLength}");
        }

        network = IPUtil.GetPrefixAddress(network, subnetLength);

        bool ret = table.Insert(new FullRouteEntry(IPAddr.FromAddress(network), subnetLength, "", data));

        return ret;
    }

    public T? Lookup(IPAddress target, [NotNullWhen(true)] out IPAddr? subnet, out int subnetLength)
    {
        FullRoute table;

        switch (target.AddressFamily)
        {
            case AddressFamily.InterNetwork:
                table = this.FullRoute4;
                break;

            case AddressFamily.InterNetworkV6:
                table = this.FullRoute6;
                break;

            default:
                throw new CoresException("Invalid AddressFamily");
        }

        var e = table.Lookup(IPAddr.FromAddress(target));

        if (e == null)
        {
            subnet = null;
            subnetLength = 0;
            return default;
        }

        subnet = e.Address;
        subnetLength = e.SubnetLength;

        return (T)e.TmpObject!;
    }
}

public class FullRoute
{
    public readonly AddressFamily AddressFamily;
    public Dictionary<FullRouteEntry, int> BulkList = new Dictionary<FullRouteEntry, int>();
    public FullRouteEntry? DefaultEntry = null;
    public RadixTrie? Trie = null;
    readonly bool is_readonly = false;
    public readonly int AddressSize = 0;

    public int Count => this.BulkList.Count;

    public FullRoute(AddressFamily addressFamily)
    {
        this.AddressFamily = addressFamily;
        this.AddressSize = IPAddr.GetAddressSizeFromAddressFamily(this.AddressFamily);
    }

    public FullRoute(AddressFamily addressFamily, Buf buf)
    {
        this.AddressFamily = addressFamily;
        this.AddressSize = IPAddr.GetAddressSizeFromAddressFamily(this.AddressFamily);

        this.is_readonly = true;

        // version
        int ver = (int)buf.ReadInt();
        if (ver != 1)
        {
            throw new ApplicationException("ver != 1");
        }

        // addr family
        int fam = (int)buf.ReadInt();
        if (fam != (int)addressFamily)
        {
            throw new ApplicationException("wrong address_family");
        }

        RadixNode root = new RadixNode(null);
        this.Trie = new RadixTrie(root);

        ReadDumpNode(buf, root);
    }

    public string ToCsv()
    {
        StringWriter w = new StringWriter();

        string ip_type = "IPv4";
        if (this.AddressFamily == AddressFamily.InterNetworkV6)
        {
            ip_type = "IPv6";
        }

        WriteCreditHeaderString(w, ip_type + " Full Route",
            this.Trie!.Count.ToString() + " routes");

        w.WriteLine("#NetworkAddress,SubnetLength,OriginAS,AS_PATH");

        ArrayList o = this.Trie.EnumAllObjects();

        o.Sort();

        foreach (FullRouteEntry? e in o)
        {
            w.WriteLine(e!.ToCsvLine());
        }

        return w.ToString();
    }

    void ReadDumpNode(Buf buf, RadixNode n)
    {
        int len = (int)buf.RawReadInt();
        n.Label = buf.Read((uint)len);
        int flag = (int)buf.RawReadInt();
        if (flag != 0)
        {
            FullRouteEntry e = new FullRouteEntry(buf, this.AddressSize);

            this.Trie!.Count++;

            n.Object = e;
        }

        int count = (int)buf.RawReadInt();
        int i;
        for (i = 0; i < count; i++)
        {
            RadixNode cn = new RadixNode(n);
            ReadDumpNode(buf, cn);

            n.SubNodes.Add(cn);
        }
    }

    void DumpNode(Buf buf, RadixNode n)
    {
        buf.RawWriteInt((uint)n.Label.Length);
        buf.Write(n.Label);
        FullRouteEntry? e = n.Object as FullRouteEntry;
        if (e == null)
        {
            buf.RawWriteInt(0);
        }
        else
        {
            buf.RawWriteInt(1);
            e.Dump(buf);
        }

        buf.RawWriteInt((uint)n.SubNodes.Count);
        foreach (RadixNode cn in n.SubNodes)
        {
            DumpNode(buf, cn);
        }
    }

    public void Dump(Buf buf)
    {
        UpdateTrie();

        // version
        buf.WriteInt(1);

        // addr family
        buf.WriteInt((uint)this.AddressFamily);

        DumpNode(buf, this.Trie!.Root);
    }

    public bool Insert(FullRouteEntry e)
    {
        if (is_readonly)
        {
            throw new ApplicationException("readonly");
        }

        if (this.BulkList.ContainsKey(e) == false)
        {
            this.BulkList.Add(e, 0);
        }
        else
        {
            return false;
        }

        if (e.SubnetLength == 0)
        {
            // サブネット長 0 はすべてを包含するため特別である
            this.DefaultEntry = e;
        }

        this.Trie = null;

        return true;
    }

    public void UpdateTrie()
    {
        if (is_readonly)
        {
            return;
        }

        if (this.Trie != null)
        {
            return;
        }

        List<FullRouteEntry> tmp = new List<FullRouteEntry>();

        foreach (FullRouteEntry e in this.BulkList.Keys)
        {
            if (e.SubnetLength >= 1)
            {
                tmp.Add(e);
            }
        }

        tmp.Sort(FullRouteEntry.CompareBySubnetLength);

        this.Trie = new RadixTrie();
        foreach (FullRouteEntry e in tmp)
        {
            RadixNode n = Trie.Insert(e.GetBinaryBytes())!;

            n.Object = e;
        }
    }

    public FullRouteEntry? Lookup(IPAddr addr)
    {
        if (addr.AddressFamily != this.AddressFamily)
        {
            throw new ApplicationException("addr.AddressFamily != this.AddressFamily");
        }

        UpdateTrie();

        byte[] key = addr.GetBinaryBytes();

        RadixNode? n = this.Trie!.Lookup(key);
        if (n == null)
        {
            if (this.DefaultEntry != null)
            {
                return this.DefaultEntry;
            }
            return null;
        }

        n = n.TraverseParentNonNull();
        if (n == null)
        {
            if (this.DefaultEntry != null)
            {
                return this.DefaultEntry;
            }
            return null;
        }

        FullRouteEntry? ret = (FullRouteEntry?)n.Object;
        if (ret == null)
        {
            return null;
        }
        /*
        if (addr.GetBinaryString().StartsWith(ret.GetBinaryString()) == false)
        {
            return null;
        }*/

        return ret;
    }

    public void InsertFromBirdText(string str)
    {
        StringReader r = new StringReader(str);
        string? current_ip_and_subnet = null;
        string tag = "BGP.as_path:";

        int num_insert = 0;

        while (true)
        {
            string? line = r.ReadLine();

            /*if (num_insert >= 10000)
            {
                break;
            }*/

            if (line == null)
            {
                break;
            }

            try
            {
                if (Str.IsEmptyStr(line) == false)
                {
                    if (line.StartsWith("#") == false)
                    {
                        if (line[0] == ' ' || line[0] == '\t')
                        {
                            // find as_path
                            if (current_ip_and_subnet != null)
                            {
                                int i = line.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
                                if (i != -1)
                                {
                                    int j = i + tag.Length;

                                    string as_path_str = line.Substring(j).Trim();

                                    FullRouteEntry e = FullRouteEntry.Parse(current_ip_and_subnet, as_path_str, this.AddressFamily);
                                    current_ip_and_subnet = null;

                                    Insert(e);
                                    num_insert++;
                                }
                            }
                        }
                        else
                        {
                            // ip address
                            string[] tokens = line.Split(Str.standardSplitChars, StringSplitOptions.RemoveEmptyEntries);

                            if (tokens.Length >= 1)
                            {
                                current_ip_and_subnet = tokens[0];
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }
    }

    public static string GetSubnetMaskBinaryStr(int len, AddressFamily family)
    {
        int size = GetMaxSubnetSize(family);

        len = Math.Min(len, size);

        int padSize = size - len;

        return Str.MakeCharArray('1', len) + Str.MakeCharArray('0', padSize);
    }

    public static int GetMaxSubnetSize(AddressFamily family)
    {
        if (family == AddressFamily.InterNetwork)
        {
            return 32;
        }
        else if (family == AddressFamily.InterNetworkV6)
        {
            return 128;
        }
        else
        {
            throw new ApplicationException("family is not IP.");
        }
    }

    public static int[] ParseAsPath(string str)
    {
        string[] tokens = str.Split(Str.standardSplitChars, StringSplitOptions.RemoveEmptyEntries);

        List<int> ret = new List<int>();

        foreach (string s in tokens)
        {
            ret.Add(Str.StrToInt(s));
        }

        return ret.ToArray();
    }

    public static void WriteCreditHeaderString(StringWriter w, string title, string summary)
    {
        WriteCreditHeaderString(w, title, summary, false);
    }
    public static void WriteCreditHeaderString(StringWriter w, string title, string summary, bool noSoftEtherCredit)
    {
        w.WriteLine("# {0}" + (noSoftEtherCredit ? "" : " - by open.ad.jp AS59103"), title);
        w.WriteLine("# Generated on " + DateTime.Now.ToString("s").Replace("T", " "));
        w.WriteLine("# ");
        w.WriteLine("# {0}", summary);
        //			w.WriteLine("# ");
        //			w.WriteLine("# THIS DATABASE IS PROVIDED \"AS IS\" AND ANY EXPRESS OR IMPLIED WARRANTIES, \r\n# INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY \r\n# AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL \r\n# THE DISTRIBUTOR BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, \r\n# EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, \r\n# PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR \r\n# PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF \r\n# LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING \r\n# NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS \r\n# DATABASE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.");
        w.WriteLine();
    }

    public static BigNumber ByteToBigNumber(byte[] data, AddressFamily af)
    {
        if (af == AddressFamily.InterNetwork)
        {
            if (data.Length != 4)
            {
                throw new ApplicationException("data.Length != 4");
            }

            uint a1 = BitConverter.ToUInt32(Util.EndianRetByte(data), 0);
            long b1 = (long)((ulong)a1);

            return new BigNumber(b1);
        }
        else if (af == AddressFamily.InterNetworkV6)
        {
            if (data.Length != 16)
            {
                throw new ApplicationException("data.Length != 16");
            }

            uint a1 = BitConverter.ToUInt32(Util.EndianRetByte(data), 12);
            uint a2 = BitConverter.ToUInt32(Util.EndianRetByte(data), 8);
            uint a3 = BitConverter.ToUInt32(Util.EndianRetByte(data), 4);
            uint a4 = BitConverter.ToUInt32(Util.EndianRetByte(data), 0);

            long b1 = (long)((ulong)a1);
            long b2 = (long)((ulong)a2);
            long b3 = (long)((ulong)a3);
            long b4 = (long)((ulong)a4);

            BigNumber c1 = new BigNumber(b1);
            c1 *= 0x100000000UL;
            c1 *= 0x100000000UL;
            c1 *= 0x100000000UL;

            BigNumber c2 = new BigNumber(b2);
            c2 *= 0x100000000UL;
            c2 *= 0x100000000UL;

            BigNumber c3 = new BigNumber(b3);
            c3 *= 0x100000000UL;

            BigNumber c4 = new BigNumber(b4);

            return c1 + c2 + c3 + c4;
        }
        else
        {
            throw new ApplicationException("invalid AddressFamily");
        }
    }

    public static byte[] BigNumberToByte(BigNumber bi, AddressFamily af)
    {
        if (af == AddressFamily.InterNetwork)
        {
            long b1 = bi.LongValue();
            uint a1 = (uint)((ulong)b1);

            return Util.EndianRetByte(BitConverter.GetBytes(a1));
        }
        else if (af == AddressFamily.InterNetworkV6)
        {
            BigNumber c4 = bi % 0x100000000UL;
            BigNumber c3 = (bi / 0x100000000UL) % 0x100000000UL;
            BigNumber c2 = (bi / 0x100000000UL / 0x100000000UL) % 0x100000000UL;
            BigNumber c1 = (bi / 0x100000000UL / 0x100000000UL / 0x100000000UL) % 0x100000000UL;

            long b1 = c1.LongValue();
            uint a1 = (uint)((ulong)b1);

            long b2 = c2.LongValue();
            uint a2 = (uint)((ulong)b2);

            long b3 = c3.LongValue();
            uint a3 = (uint)((ulong)b3);

            long b4 = c4.LongValue();
            uint a4 = (uint)((ulong)b4);

            byte[] ret = new byte[16];
            Util.CopyByte(ret, 0, Util.EndianRetByte(BitConverter.GetBytes(a1)));
            Util.CopyByte(ret, 4, Util.EndianRetByte(BitConverter.GetBytes(a2)));
            Util.CopyByte(ret, 8, Util.EndianRetByte(BitConverter.GetBytes(a3)));
            Util.CopyByte(ret, 12, Util.EndianRetByte(BitConverter.GetBytes(a4)));
            return ret;
        }
        else
        {
            throw new ApplicationException("invalid AddressFamily");
        }
    }
}
