// Run as a .NET 8 console program with ShaderCatalog.cs.
// Define UNITY_EDITOR and UNITY_6000_0_OR_NEWER. Run in the extracted ZIP root.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Collections.Generic;
using Teleology;

static class ShaderCatalogTests
{
    static int count;
    static void Require(bool condition,string name)
    {
        if(!condition) throw new Exception("Unexpected shader policy for "+name);
        count++;
    }
    static JsonProperty[] Shaders(string name) =>
        JsonDocument.Parse(File.ReadAllText("Tests/"+name+"-result.json")).RootElement.GetProperty("shaders").EnumerateObject().ToArray();
    static void Main()
    {
        var stock=Shaders("shader-inventory"); var custom=Shaders("custom-sources");
        Require(ShaderCatalog.Stock.SequenceEqual(stock.Select(x=>x.Name)),"stock order");
        Require(stock.Length==22 && custom.Length==120,"counts");
        Require(ShaderCatalog.IsBuiltIn("Resources/unity_builtin_extra"),"builtin shader");
        Require(ShaderCatalog.IsBuiltIn("Library/unity default resources"),"builtin mesh");
        foreach(var path in new[]{null,"","Assets/Unlit.shader","Resources/unity_builtin_extra_copy","Library/unity default resources.bak"})
            Require(!ShaderCatalog.IsBuiltIn(path),"non-stock resource "+path);
        var candidates=new HashSet<string>();
        foreach(var row in stock.Concat(custom))
        {
            string n=row.Name;
            Require(ShaderCatalog.Family(n)!="対象外",n);
            if(ShaderCatalog.NativeBase(n))
            {
                candidates.Add(n);
                Require(!ShaderCatalog.NativeBase(n+" Outline") && !ShaderCatalog.NativeBase("Hidden/Locked/"+n),n);
                Require(ShaderCatalog.Family(n)!="Custom",n);
                Require(new[]{"explicit","UsePass provider","generator template","surface-generated candidate"}
                    .Contains(row.Value.GetProperty("instancing_source").GetString()),n);
                Require(!row.Value.TryGetProperty("grab_pass",out var p) || !p.GetBoolean() || n=="Mochie/Standard",n);
            }
        }
        Require(stock.Count(s=>candidates.Contains(s.Name))==4,"stock candidates");
        Require(custom.Count(s=>candidates.Contains(s.Name))==26,"custom candidates");
        foreach(string n in new[]{"LTCGI/Standard",".poiyomi/Poiyomi Pro","Hidden/lilToonFur","Hidden/lilToonOutline",
            "Mochie/Water","Mochie/Glass","orels1/Toon/Transparent","VRChat/Mobile/Toon Lit",
            "MyWorld/Standard","Hidden/Locked/foo","VRSL/Other/Standard","VRM/MToon","Unknown/World",""})
            Require(!ShaderCatalog.NativeBase(n),n);
        foreach(string k in new[]{"_LTCGI_ON","FurShell","STENCIL","_MTOON_OUTLINE_WORLD","_AUDIOLINK","_DISPLACEMENT",
            "SCREENSPACE","_REFRACT","_VERTEXANIMATION","Geometry","_DISTORTION"})
            Require(ShaderCatalog.Special(k),k);
        foreach(string k in new[]{"_NORMALMAP","_EMISSION","_ALPHATEST_ON","_METALLICGLOSSMAP"})
            Require(!ShaderCatalog.Special(k),k);
        Require(ShaderCatalog.IsAlpha("Teleology/Unlit Transparent Cutout") && ShaderCatalog.IsAlpha("Teleology/Unlit Transparent") &&
                !ShaderCatalog.IsAlpha("Unlit/Transparent"),"alpha");
        Console.WriteLine($"PASS {count} checks over {stock.Length+custom.Length} names. {candidates.Count} exact mesh candidates including {custom.Count(s=>candidates.Contains(s.Name))} custom.");
    }
}
