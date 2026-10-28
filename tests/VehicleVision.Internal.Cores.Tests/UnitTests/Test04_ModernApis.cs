using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VehicleVision.Internal.Cores.Basic;

using Xunit;

namespace VehicleVision.Internal.Cores.Tests;

public class Test04_ModernApis : IClassFixture<CoresLibUnitTestFixtureInstance>
{
    public Test04_ModernApis() => CoresLibUnitTestShared.Init();

    [Fact]
    public async Task SmtpPreservesUnicodeMessageAndRecipients()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream = socket.GetStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, false, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 localhost test server");
            var data = new StringBuilder();
            bool hasRecipient = false;
            while (await reader.ReadLineAsync(timeout.Token) is { } line)
            {
                if (line.StartsWith("EHLO")) await writer.WriteLineAsync("250-localhost\r\n250 SIZE 100000");
                else if (line.StartsWith("MAIL FROM:")) await writer.WriteLineAsync("250 OK");
                else if (line.StartsWith("RCPT TO:"))
                {
                    hasRecipient |= line.Contains("recipient@example.test");
                    await writer.WriteLineAsync("250 OK");
                }
                else if (line == "DATA")
                {
                    await writer.WriteLineAsync("354 End with dot");
                    while (await reader.ReadLineAsync(timeout.Token) is { } bodyLine && bodyLine != ".")
                        data.Append(bodyLine.StartsWith("..") ? bodyLine[1..] : bodyLine).Append("\r\n");
                    await writer.WriteLineAsync("250 Accepted");
                }
                else if (line == "QUIT") { await writer.WriteLineAsync("221 Bye"); break; }
                else throw new InvalidOperationException($"Unexpected SMTP command: {line}");
            }
            Assert.True(hasRecipient);
            using var messageStream = new MemoryStream(Encoding.UTF8.GetBytes(data.ToString()));
            using var message = await MimeKit.MimeMessage.LoadAsync(messageStream, timeout.Token);
            Assert.Equal("日本語の件名", message.Subject);
            Assert.Equal("日本語の本文", message.TextBody.Trim());
        }, timeout.Token);
        var body = new SmtpBody(new MailAddress("sender@example.test"), new MailAddress("recipient@example.test"), "日本語の件名", "日本語の本文");
        await body.SendAsync(new SmtpConfig("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, false, "", ""), timeout.Token);
        await server;
    }
}
