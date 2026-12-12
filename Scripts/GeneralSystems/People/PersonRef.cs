using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 按族谱认人：存着的单位编号会失效——人被并回人口转成虚拟族人后实体没了，再落成时又换了新编号——
// 权臣、名将名臣这类记着"某个人"的数据就把在世的人当成死了(用户 2026-11-18 选"改存族谱 id")。
// 这里按族谱身份找回这个人：在地图上的直接取；转成了虚拟族人的，真要他本人做事时才落成一次并改记新编号
// (只读、显示的地方传 realize: false 或用 PersonView.Of；2026-12-01 第 5 期：以前读权臣也落成，界面一读就把他落成了)。
// 另外这些要角留在地图上不并回人口(Keeps，见 CityPopulationSystem.IsNotable)：并回人口会丢名望、政绩，落成回来只是个白身
public static class PersonRef
{
    public static bool Alive(Actor actor) => actor?.data != null && !actor.isRekt() && actor.isAlive();

    // 存着的人：有族谱身份编号的先按它找(一步查表)，其次单位编号(转成虚拟族人时族谱仍记着这个编号)
    public static PersonalClanIdentity Person(long actorId, long identityId)
    {
        PersonalClanIdentity person = identityId > 0 ? SpecificClanManager.getPerson(identityId) : null;
        return person ?? (actorId > 0 ? SpecificClanManager.PersonByActorId(actorId) : null);
    }

    // 找回存着的人。actorId、identityId 就地改成最新的(落成换了编号、旧档没记族谱身份的都补上)。
    // realize 为假时只认地图上的(虚拟族人返回空，人在不在世看 Person(..).is_alive，读名字等看 PersonView.Of)；
    // 为真时转成了虚拟族人的落成——只给真要他本人做事的地方用(权臣月结、幕府天皇复位)，只读、显示的传假
    public static Actor Resolve(ref long actorId, ref long identityId, bool realize = true)
    {
        if (actorId <= 0 && identityId <= 0 || World.world == null) return null;
        Actor actor = actorId > 0 ? World.world.units?.get(actorId) : null;
        if (Alive(actor))
        {
            identityId = actor.GetPersonalIdentity()?.id ?? identityId;
            // 要他本人办事：续上办事租约(纯净地图下复用地图上现成的实体，不然隔几天月度并入就把他并回，见 CourtBodies)
            if (realize) CourtBodies.Lease(actor);
            return actor;
        }
        PersonalClanIdentity person = Person(actorId, identityId);
        if (person == null || !person.is_alive) return null;
        identityId = person.id;
        if (!KinRoster.OnMap(person) && !realize) return null;
        actor = Present(person);
        if (actor == null) return null;
        actorId = actor.id;
        return actor;
    }

    // 人物视图(人物表第 1 期的双轨，见 People)：按单位编号、族谱编号找人物表里的这个人，不落成实体。
    // 地图上有实体的人，人物表按实体同步着；没有实体的(虚拟族人、故人)就是人物表里记的。没进表的返回空
    public static EmpireCraft.Scripts.Data.Person Look(long actorId, long identityId)
    {
        // 给了族谱身份的先按身份认(两个族谱人记着同一个旧单位编号时，单位编号会认错人)
        EmpireCraft.Scripts.Data.Person person = identityId > 0 ? People.OfIdentity(identityId) : null;
        if (person != null) return person;
        person = actorId > 0 ? People.Get(actorId) : null;
        if (person != null && (identityId <= 0 || person.identity <= 0 || person.identity == identityId)) return person;
        return actorId > 0 ? People.OfIdentity(SpecificClanManager.PersonByActorId(actorId)?.id ?? -1L) : null;
    }

    // 族谱里在世的人：在地图上的直接取，虚拟族人落成
    public static Actor Present(PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive) return null;
        if (KinRoster.OnMap(person))
        {
            // 复用现成的实体办事：续上办事租约(见 CourtBodies)
            CourtBodies.Lease(person._actor);
            return person._actor;
        }
        if (!person.is_virtual) return null;
        Actor actor = person.Realize();
        return Alive(actor) ? actor : null;
    }

    // 真要用这个人了才取实体(2026-12-01 第 5 期，列候选按族谱判、真用人才落成)：地图上的照 fit 判；
    // 虚拟族人这时落成、照 fit 复核，不合格的当场并回人口。fresh 为真表示实体是为这件事刚落成的——
    // 事没办成(立国、即位、成婚没成)要交给 Release 并回人口
    public static Actor Take(PersonalClanIdentity person, Func<Actor, bool> fit, out bool fresh)
    {
        fresh = false;
        if (person == null || !person.is_alive) return null;
        if (KinRoster.OnMap(person))
        {
            if (fit != null && !fit(person._actor)) return null;
            // 复用现成的实体办事(即位、挂帅、立国……)：续上办事租约，不然他若是一个多月前为别的事落成的，隔几天月度并入就把他并回(见 CourtBodies)
            CourtBodies.Lease(person._actor);
            return person._actor;
        }
        if (!person.is_virtual) return null;
        Actor actor = KinRoster.RealizeFirst(new[] { person }, fit, 1);
        fresh = Alive(actor);
        return fresh ? actor : null;
    }

    // 为某件事刚落成、事又没办成的人当场并回人口；地图上本来就有的人(fresh 为假)不动。君主、城主不并(见 VirtualGenealogySystem.Unrealize)
    public static void Release(Actor actor, bool fresh)
    {
        if (fresh) VirtualGenealogySystem.Unrealize(actor);
    }

    // 记着族谱身份的要角留在地图上：名将名臣、权臣、君主(储君)的生父母与配偶妃嫔、先君遗孀(太后)。
    // 有小人的模式用；纯净地图下(2026-12-03 7.6 收尾)这些人都按族谱身份认，不再为此留实体(见 CourtBodies)，只在旧档转换前沿用旧口径
    public static bool Keeps(Actor actor)
    {
        if (actor?.data == null || actor.isRekt()) return false;
        if (FamousTalentSystem.IsFamous(actor)) return true;
        Kingdom kingdom = actor.kingdom;
        Empire empire = kingdom?.GetEmpire();
        if (empire?.data != null && empire.data.powerful_minister_id == actor.id) return true;
        if (ConsortKinSystem.IsChief(actor)) return true;
        // 幕府下的天皇(见 BakufuSystem.Emperor)
        if (empire?.data != null && empire.data.court_emperor_id == actor.id) return true;
        PersonalClanIdentity me = actor.GetPersonalIdentity();
        if (me == null) return false;
        foreach (long childId in me.children)
            if (Ruling(SpecificClanManager.getPerson(childId))) return true;
        PersonalClanIdentity spouse = me.lover.identity > 0 ? SpecificClanManager.getPerson(me.lover.identity) : null;
        if (spouse != null)
        {
            if (Ruling(spouse)) return true;
            if (!spouse.is_alive && kingdom != null && kingdom.GetOrCreate().last_ruler_identity_id == spouse.id) return true;
            if (!spouse.is_alive && empire != null && PreviousEmperor(empire) == spouse.id) return true;
        }
        if (me.is_concubine && kingdom != null)
            // 君主按人认(没有实体的君主的妃嫔也算，见 KingdomRulers)；储君照旧只看有实体的
            foreach (PersonalClanIdentity lord in new[]
                     {
                         kingdom.RulerPerson().Identity, (kingdom.HasHeir() ? kingdom.GetHeir() : null)?.GetPersonalIdentity()
                     })
                if (lord?.concubines?.Exists(pair => pair.Item2 == me.id) == true) return true;
        return false;
    }

    // 在位的君主或储君(在地图上)
    private static bool Ruling(PersonalClanIdentity person)
    {
        if (!KinRoster.OnMap(person)) return false;
        Actor actor = person._actor;
        return actor.IsRulerPerson() || actor.kingdom != null && actor.kingdom.HasHeir() && actor.kingdom.GetHeir() == actor;
    }

    // 帝国上一位皇帝的族谱身份(见 Empire.GetPreviousEmperorWife)
    private static long PreviousEmperor(Empire empire)
    {
        var history = empire.data.history;
        if (history == null) return -1L;
        for (int i = history.Count - 1; i >= 0; i--)
            if (history[i] != null && history[i].id > 0)
                return SpecificClanManager.PersonByActorId(history[i].id)?.id ?? -1L;
        return -1L;
    }
}
