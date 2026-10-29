// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.FileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

// IPA Cores.NET
//
// Copyright (c) 2019- IPA CyberLab.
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

// Author: Daiyuu Nobori
// Description

using System;
using System.Buffers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using System.Net.Mail;
using System.Security.Cryptography;
using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;
using Microsoft.Extensions.Options;
using System.Xml;
using VehicleVision.Internal.Cores.Basic.Legacy;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using System.Globalization;

namespace VehicleVision.Internal.Cores.Basic;

public static partial class CoresConfig
{
    public static partial class DefaultExpandIncludesSettings
    {
        public static readonly Copenhagen<int> WebTimeoutMsecs = 5 * 1000;
        public static readonly Copenhagen<int> WebTryCount = 2;
        public static readonly Copenhagen<int> WebRetryIntervalMsecs = 100;
    }
}

public class ExpandIncludesSettings
{
    public int MaxIncludes { init; get; } = 16;
    public CachedDownloaderSettings DownloaderSettings { init; get; } = new CachedDownloaderSettings();
    public bool AllowIncludeLocalFileByLocalFile { init; get; } = true;
    public bool AllowIncludeLocalFileByNetworkFile { init; get; } = false;
    public Encoding? Encoding { init; get; } = null;
    public int MaxReadFileSize { init; get; } = Consts.MaxLens.MaxCachedFileDownloadSizeDefault;
}

public static partial class MiscUtil
{

    // ファイルの #include を展開する
    public static async Task<string> ExpandIncludesToStrAsync(string srcFileBody, FilePath? srcFilePathIfPhysicalFile = null, ExpandIncludesSettings? settings = null, CancellationToken cancel = default, string? newLineStr = null)
    {
        var tmp = await ExpandIncludesToListAsync(srcFileBody, srcFilePathIfPhysicalFile, settings, cancel);

        return tmp._LinesToStr(newLineStr);
    }
    public static async Task<List<string>> ExpandIncludesToListAsync(string srcFileBody, FilePath? srcFilePathIfPhysicalFile = null, ExpandIncludesSettings? settings = null, CancellationToken cancel = default)
    {
        settings ??= new ExpandIncludesSettings
        {
            DownloaderSettings = new CachedDownloaderSettings(flags: CachedDownloaderFlags.None,
                webOptions: new WebApiOptions(new WebApiSettings { Timeout = CoresConfig.DefaultExpandIncludesSettings.WebTimeoutMsecs, MaxRecvSize = Consts.MaxLens.MaxCachedFileDownloadSizeDefault }),
                maxTry: CoresConfig.DefaultExpandIncludesSettings.WebTryCount,
                retryInterval: CoresConfig.DefaultExpandIncludesSettings.WebRetryIntervalMsecs),
        };

        List<string> destLines = new List<string>();

        RefInt counter = new RefInt();

        await ProcessAsync(destLines, srcFileBody, srcFilePathIfPhysicalFile, counter);

        return destLines;

        async Task ProcessAsync(List<string> destLines, string srcFileBody, FilePath? srcFilePathIfPhysicalFile, RefInt includeCount)
        {
            includeCount.Increment();

            var fs = srcFilePathIfPhysicalFile?.FileSystem ?? null;

            var lines = srcFileBody._GetLines();

            foreach (var line in lines)
            {
                string tmp = line.Trim(' ', '　', '\t');
                bool consumed = false;

                if (tmp.StartsWith("#include", StringComparison.InvariantCultureIgnoreCase) && tmp.Length >= 9)
                {
                    if (tmp[8] == ' ' || tmp[8] == '\t' || tmp[8] == '　')
                    {
                        string name = tmp.Substring(9);
                        name = name._RemoveQuotation().Trim();

                        if (name._IsFilled())
                        {
                            if (includeCount > settings!.MaxIncludes)
                            {
                                throw new CoresLibException($"'{line}': includeCount ({includeCount}) > settings.MaxIncludes ({settings.MaxIncludes})");
                            }

                            if (name.StartsWith("http://", StrCmpi) || name.StartsWith("https://", StrCmpi))
                            {
                                // HTTP URL
                                var r = await CachedDownloader.DownloadAsync(name, cancel, settings!.DownloaderSettings);

                                var encoding = settings.Encoding;

                                string targetBody;

                                if (encoding == null)
                                    targetBody = Str.DecodeStringAutoDetect(r.Data.Span, out _);
                                else
                                    targetBody = Str.DecodeString(r.Data.Span, encoding, out _);

                                await ProcessAsync(destLines, targetBody, null, includeCount);
                            }
                            else
                            {
                                // ローカルファイル
                                if (fs == null)
                                {
                                    throw new CoresLibException($"'{line}': Current file is not a local file.");
                                }

                                if (settings!.AllowIncludeLocalFileByNetworkFile == false && srcFilePathIfPhysicalFile == null)
                                {
                                    throw new CoresLibException($"'{line}': AllowIncludeLocalFileByNetworkFile == false");
                                }

                                name = fs.PathParser.NormalizeDirectorySeparatorIncludeWindowsBackslash(name);

                                string targetFilePath = srcFilePathIfPhysicalFile!.GetParentDirectory().Combine(name);

                                var targetBody = await fs.ReadStringFromFileAsync(targetFilePath, settings.Encoding, settings.MaxReadFileSize, FileFlags.None, cancel: cancel);

                                await ProcessAsync(destLines, targetBody, targetFilePath, includeCount);
                            }

                            consumed = true;
                        }
                    }
                }

                if (consumed == false)
                {
                    destLines.Add(line);
                }
            }
        }
    }

    public static async Task<List<string>> ReadIncludesFileLinesAsync(string srcFilePathOrUrl, ExpandIncludesSettings? settings = null, CancellationToken cancel = default)
    {
        string srcBody;
        FilePath? srcFilePathIfPhysicalFile;

        if (srcFilePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || srcFilePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            // URL
            srcBody = "#include " + srcFilePathOrUrl + "\n";
            srcFilePathIfPhysicalFile = null;
        }
        else
        {
            // Local file
            srcBody = await Lfs.ReadStringFromFileAsync(srcFilePathOrUrl, cancel: cancel);
            srcFilePathIfPhysicalFile = srcFilePathOrUrl;
        }

        return await MiscUtil.ExpandIncludesToListAsync(srcBody, srcFilePathIfPhysicalFile, settings, cancel);
    }

    public static async Task ExpandIncludesFileAsync(string srcFilePathOrUrl, string destFilePath, ExpandIncludesSettings? settings = null, CancellationToken cancel = default, string? newLineStr = null, bool writeBom = false)
    {
        var list = await ReadIncludesFileLinesAsync(srcFilePathOrUrl, settings, cancel);

        byte[] data = list._LinesToStr(newLineStr)._GetBytes_UTF8(writeBom);

        await Lfs.WriteDataToFileAsync(destFilePath, data, FileFlags.WriteOnlyIfChanged, false, cancel, true);
    }
}

public class SimpleHttpDownloaderMetaData
{
    public string Url { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string MediaType { get; set; } = "";
    public int Size { get; set; }
    public string HashSha256 { get; set; } = "";
    public DateTimeOffset TimeStamp { get; set; } = Util.ZeroDateTimeOffsetValue;
}

[Flags]
public enum CachedDownloaderFlags
{
    None = 0,
    AlwaysUseCacheIfExists,
}

public class CachedDownloaderSettings
{
    public DirectoryPath CacheRootDirPath { get; }
    public CachedDownloaderFlags Flags { get; }
    public WebApiOptions WebOptions { get; }
    public int MaxTry { get; }
    public int RetryInterval { get; }

    public CachedDownloaderSettings(DirectoryPath? cacheRootDirPath = null, CachedDownloaderFlags flags = CachedDownloaderFlags.None,
        WebApiOptions? webOptions = null, int maxTry = 1, int retryInterval = 1000)
    {
        this.CacheRootDirPath = cacheRootDirPath ?? new DirectoryPath(Lfs.PathParser.Combine(Env.AppLocalDir, "CachedDownloader"), Lfs);
        this.Flags = flags;
        this.WebOptions = webOptions ?? new WebApiOptions(new WebApiSettings { MaxRecvSize = Consts.MaxLens.MaxCachedFileDownloadSizeDefault });
        this.MaxTry = Math.Max(MaxTry, 1);
        this.RetryInterval = Math.Max(retryInterval, 0);
    }
}

public class CachedDownloaderResult
{
    public Memory<byte> Data { get; set; }

    public SimpleHttpDownloaderMetaData MetaData;

    public bool FromCache { get; set; }

    public CachedDownloaderResult(Memory<byte> data, SimpleHttpDownloaderMetaData metaData, bool fromCache)
    {
        this.Data = data;
        this.MetaData = metaData;
        this.FromCache = fromCache;
    }
}

public static class CachedDownloader
{
    public static async Task<CachedDownloaderResult> DownloadAsync(string url, CancellationToken cancel = default, CachedDownloaderSettings? settings = null)
    {
        settings ??= new CachedDownloaderSettings();

        var fs = settings.CacheRootDirPath.FileSystem;

        url = url.Trim();

        var flags = settings.Flags;

        // URL からハッシュを生成
        string urlHashStr = url._HashSHA256()._GetHexString().ToLowerInvariant();

        // URL ハッシュからサブディレクトリ名を生成
        string dirPath = settings.CacheRootDirPath.Combine(urlHashStr.Substring(0, 2), urlHashStr);
        string metaDataPath = fs.PathParser.Combine(dirPath, "metadata.json");
        string contentsPath = fs.PathParser.Combine(dirPath, "contents.dat");

        if (settings.Flags.Bit(CachedDownloaderFlags.AlwaysUseCacheIfExists))
        {
            // AlwaysUseCacheIfExists フラグが付いている場合は、キャッシュがもし存在すれば、ダウンロードはせずにキャッシュをすぐに返す
            var cached = await TryLoadCacheFileAndMetaDataAsync();
            if (cached != null)
            {
                return cached;
            }
        }

        // 本家からダウンロードを試みる。
        try
        {
            var downloaded = await DownloadRealAsync();

            // ダウンロード成功。キャッシュに保存する。
            await SaveCacheFileAndMetaDataAsync(downloaded.MetaData, downloaded.Data);

            return downloaded;
        }
        catch
        {
            // ダウンロード失敗。すでにキャッシュされているデータがないかどうか調べる。もしあれば、それを返す。
            var cached = await TryLoadCacheFileAndMetaDataAsync();

            if (cached != null)
            {
                return cached;
            }

            // キャッシュがなければ、例外をそのまま返す
            throw;
        }

        // ファイルキャッシュに書き込みする関数 (なお、全く同一のファイルがすでに存在する場合は、キャッシュへの書き込みはしない)
        async Task SaveCacheFileAndMetaDataAsync(SimpleHttpDownloaderMetaData metaData, Memory<byte> data)
        {
            try
            {
                // ルートディレクトリがまだない場合は作成する。NTFS 圧縮フラグを有効にする。
                await fs.CreateDirectoryAsync(settings.CacheRootDirPath, FileFlags.OnCreateSetCompressionFlag, cancel);
            }
            catch { }

            await fs.CreateDirectoryAsync(dirPath, cancel: cancel);

            await fs.WriteDataToFileAsync(contentsPath, data, cancel: cancel, flags: FileFlags.WriteOnlyIfChanged);

            await fs.WriteJsonToFileAsync(metaDataPath, metaData, cancel: cancel, flags: FileFlags.WriteOnlyIfChanged);
        }

        // キャッシュされているファイルとメタデータを読み込んでみて問題なければデータを返す関数
        async Task<CachedDownloaderResult?> TryLoadCacheFileAndMetaDataAsync()
        {
            try
            {
                checked
                {
                    if (await fs.IsFileExistsAsync(metaDataPath, cancel) == false) return null;
                    if (await fs.IsFileExistsAsync(contentsPath, cancel) == false) return null;

                    var metaData = await fs.ReadJsonFromFileAsync<SimpleHttpDownloaderMetaData>(metaDataPath, cancel: cancel);
                    if (metaData == null) return null;

                    var fileData = await fs.ReadDataFromFileAsync(contentsPath, metaData.Size + 8, cancel: cancel);
                    if (fileData.Length != metaData.Size) return null;

                    string sha256 = Secure.HashSHA256(fileData.Span)._GetHexString();
                    if (Str.IsSameHex(sha256, metaData.HashSha256) == false) return null;

                    return new CachedDownloaderResult(fileData, new SimpleHttpDownloaderMetaData
                    {
                        Size = fileData.Length,
                        ContentType = metaData.ContentType,
                        MediaType = metaData.MediaType,
                        Url = metaData.Url,
                        HashSha256 = sha256,
                        TimeStamp = metaData.TimeStamp,
                    }, true);
                }
            }
            catch
            {
                return null;
            }
        }

        // 実際にサーバーからダウンロードを行なう関数
        async Task<CachedDownloaderResult> DownloadRealAsync()
        {
            return await RetryHelper.RunAsync(async () =>
            {
                var r = await SimpleHttpDownloader.DownloadAsync(url, WebMethods.GET, options: settings.WebOptions, cancel: cancel);

                CachedDownloaderResult ret = new CachedDownloaderResult(r.Data, new SimpleHttpDownloaderMetaData
                {
                    Size = r.Data.Length,
                    ContentType = r.ContentType,
                    MediaType = r.MediaType,
                    Url = url,
                    HashSha256 = Secure.HashSHA256(r.Data)._GetHexString(),
                    TimeStamp = DtOffsetNow,
                }, false);

                return ret;
            },
            tryCount: settings.MaxTry,
            retryInterval: settings.RetryInterval,
            cancel: cancel,
            randomInterval: true,
            noDebugMessage: true);
        }
    }
}
