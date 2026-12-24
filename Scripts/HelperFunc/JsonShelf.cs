using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.HelperFunc;

// 存在本机设置目录里的一份清单(旗库、自创的爵号)，不跟存档走：所有存档共用，更新模组都还在
public sealed class JsonShelf<T> where T : class
{
    private readonly Func<string> _path;
    private readonly Predicate<T> _clean;
    private readonly string _label;
    private List<T> _all;

    // path：文件放哪；clean：读进来的一条能不能用(顺带补正)；label：日志里叫什么
    public JsonShelf(string label, Func<string> path, Predicate<T> clean)
    {
        _label = label;
        _path = path;
        _clean = clean;
    }

    // 清单变过一回加一
    public int Version { get; private set; }

    // 读不出来(文件被占着)答 null，下回再试，免得拿空的盖掉；内容坏了的另存一份 .bad 再从空的开始
    public List<T> Load()
    {
        if (_all != null) return _all;
        string path = _path();
        try
        {
            if (!File.Exists(path)) return _all = new List<T>();
            string text = File.ReadAllText(path);
            List<T> read;
            try
            {
                read = JsonConvert.DeserializeObject<List<T>>(text) ?? new List<T>();
            }
            catch (JsonException exception)
            {
                File.Copy(path, path + ".bad", true);
                LogService.LogWarning($"[EmpireCraft] {_label}文件坏了，已另存为 {Path.GetFileName(path)}.bad：{exception.Message}");
                read = new List<T>();
            }
            read.RemoveAll(entry => !_clean(entry));
            return _all = read;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] {_label}读不出来：{exception.Message}");
            return null;
        }
    }

    // 先写临时文件再换上，写到一半断了不坏原来的
    public bool Save()
    {
        string path = _path(), fresh = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(fresh, JsonConvert.SerializeObject(_all));
            if (File.Exists(path)) File.Replace(fresh, path, null);
            else File.Move(fresh, path);
            Version++;
            return true;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] {_label}没存上：{exception.Message}");
            return false;
        }
    }

    // 放在最前；没存上就撤回
    public bool Add(T entry)
    {
        if (Load() is not { } all) return false;
        all.Insert(0, entry);
        if (Save()) return true;
        all.Remove(entry);
        return false;
    }

    public bool Drop(T entry)
    {
        int at = Load()?.IndexOf(entry) ?? -1;
        if (at < 0) return false;
        _all.RemoveAt(at);
        if (Save()) return true;
        _all.Insert(at, entry);
        return false;
    }

    // 下回用到时重新读文件
    public void Forget()
    {
        _all = null;
        Version++;
    }
}
