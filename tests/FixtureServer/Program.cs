using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Loopback-only test server. Fixed routes map to in-memory buffers, never to filesystem paths.
const int Port = 47329;
const string Page = """
    <!DOCTYPE html><html lang="en"><meta charset="utf-8"><title>Snatch integration fixture</title>
    <script type="application/ld+json">
    {"@context":"https://schema.org","@type":"ImageGallery","name":"Waves","image":[
     {"@type":"ImageObject","contentUrl":"/one.png"},{"@type":"ImageObject","contentUrl":"/two.png"}]}
    </script>
    <style>body{background:#151420;color:#fff;margin:8%;font:20px system-ui}
    img,video{width:26%;margin-right:2%;vertical-align:middle} h1{font-weight:500}</style>
    <h1>Snatch local fixture</h1><p>Two original images and a short video with sound.</p>
    <img src="/one.png"><img src="/two.png"><video src="/demo.mp4" controls></video></html>
    """;

static byte[] Dash(bool offerAvc)
{
    const string avc = """
        <AdaptationSet mimeType="video/mp4"><Representation id="h264" codecs="avc1.64001e" width="640"
        height="360" frameRate="24" bandwidth="750000"><BaseURL>video.mp4</BaseURL></Representation></AdaptationSet>
        """;
    return Encoding.UTF8.GetBytes($"""
        <MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT8S" minBufferTime="PT1S">
        <Period duration="PT8S">{(offerAvc ? avc : "")}
        <AdaptationSet mimeType="video/webm"><Representation id="vp9" codecs="vp9" width="640"
        height="360" frameRate="24" bandwidth="750000"><BaseURL>video.webm</BaseURL></Representation></AdaptationSet>
        <AdaptationSet mimeType="audio/mp4"><Representation id="aac" codecs="mp4a.40.2" bandwidth="96000"
        audioSamplingRate="44100"><BaseURL>demo.m4a</BaseURL></Representation></AdaptationSet>
        </Period></MPD>
        """);
}
string root = args.Length > 0 ? args[0] : Path.Combine("obj", "media");
var video = File.ReadAllBytes(Path.Combine(root, "demo.mp4"));
Dictionary<string, (string Type, byte[] Content)> media = new()
{
    ["/post"] = ("text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page)),
    ["/cover"] = ("text/html", Encoding.UTF8.GetBytes("""
        <head><script type="application/ld+json">
        {"@type":"VideoObject","name":"Original","contentUrl":"/demo.mp4","thumbnail":[
          {"url":"/gone.jpg","width":1920,"height":1080},
          {"url":"/invalid.jpg","width":1280,"height":720},
          {"url":"/two.png","width":640,"height":360}]}
        </script></head><body><img src="/one.png"><video src="/demo.mp4"></video></body>
        """)),
    ["/invalid.jpg"] = ("image/jpeg", Encoding.UTF8.GetBytes("<html>Expired</html>")),
    ["/unavailable"] = ("text/html", Encoding.UTF8.GetBytes("""
        <meta property="og:type" content="video.other"><meta property="og:image" content="/gone.jpg">
        <img src="/one.png"><video src="/demo.mp4"></video>
        """)),
    ["/no-cover"] = ("text/html", Encoding.UTF8.GetBytes("""
        <script type="application/ld+json">{"@type":"VideoObject","contentUrl":"/demo.mp4"}</script>
        <img src="/one.png"><video src="/demo.mp4"></video>
        """)),
    ["/one.png"] = ("image/png", File.ReadAllBytes(Path.Combine(root, "one.png"))),
    ["/two.png"] = ("image/png", File.ReadAllBytes(Path.Combine(root, "two.png"))),
    ["/demo.mp4"] = ("video/mp4", video),
    ["/equal.mpd"] = ("application/dash+xml", Dash(true)),
    ["/vp9.mpd"] = ("application/dash+xml", Dash(false)),
    ["/video.mp4"] = ("video/mp4", File.ReadAllBytes(Path.Combine(root, "video.mp4"))),
    ["/video.webm"] = ("video/webm", File.ReadAllBytes(Path.Combine(root, "video.webm"))),
    ["/demo.webm"] = ("video/webm", File.ReadAllBytes(Path.Combine(root, "demo.webm"))),
    ["/slow.mp4"] = ("video/mp4", video),
    ["/demo.m4a"] = ("audio/mp4", File.ReadAllBytes(Path.Combine(root, "demo.m4a")))
};

using var server = new TcpListener(IPAddress.Loopback, Port);
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
server.Start();
Console.WriteLine($"Ready http://127.0.0.1:{Port}/post");
try
{
    while (!shutdown.IsCancellationRequested)
    {
        var client = await server.AcceptTcpClientAsync(shutdown.Token);
        _ = ServeAsync(client, shutdown.Token);
    }
}
catch (OperationCanceledException) { }

async Task ServeAsync(TcpClient client, CancellationToken token)
{
    using var connection = client;
    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
    deadline.CancelAfter(TimeSpan.FromSeconds(15));
    try
    {
        var stream = client.GetStream();
        var header = new byte[8192];
        string text;
        int length = 0;
        do
        {
            int count = await stream.ReadAsync(header.AsMemory(length), deadline.Token);
            if (count == 0) return;
            length += count;
            text = Encoding.ASCII.GetString(header, 0, length);
        } while (!text.Contains("\r\n\r\n", StringComparison.Ordinal) && length < header.Length);

        var lines = text.Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length != 3 || request[0] is not ("HEAD" or "GET")) return;
        string path = request[1].Split('?')[0];
        int start = 0;
        bool range = false;
        foreach (var line in lines)
        {
            if (!line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) continue;
            range = true;
            if (!int.TryParse(line[13..].Split('-')[0], out start)) return;
        }
        if (!media.TryGetValue(path, out var item))
        {
            await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), deadline.Token);
            return;
        }
        if (start < 0 || start >= item.Content.Length) return;
        Console.WriteLine($"{request[0]} {path} {start}");
        string response = $"HTTP/1.1 {(range ? "206 Partial Content" : "200 OK")}\r\n" +
            $"Content-Type: {item.Type}\r\nContent-Length: {item.Content.Length - start}\r\n" +
            "Accept-Ranges: bytes\r\nConnection: close\r\n";
        if (range) response += $"Content-Range: bytes {start}-{item.Content.Length - 1}/{item.Content.Length}\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response + "\r\n"), deadline.Token);
        if (request[0] == "HEAD") return;
        for (int i = start; i < item.Content.Length; i += 32768)
        {
            await stream.WriteAsync(item.Content.AsMemory(i, Math.Min(32768, item.Content.Length - i)), deadline.Token);
            if (path == "/slow.mp4") await Task.Delay(80, deadline.Token);
        }
    }
    catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
}
