using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册图页的材料(见 BookPlates)：国号国旗、舆图、各国城数、历代在位、当朝君主的亲属恩怨，导出那一刻从世界里抄一份。
// 舆图是导出时的样子，已亡的国没有；历朝疆域照史册记的城单、按今天的城界拼(见 FillLands)。要读世界对象，只在主线程调
public static class BookPlateSource
{
    // 帝国的人物图上各边至多几位
    private const int Consorts = 3, Kinsmen = 4, Ties = 4, Badges = 8;

    // 书籍样式按文化的谱系；取不到文化的用华夏的
    public static BookStyle StyleOf(string culture) => BookStyle.Of(CultureDoctrines.SetOf(culture));

    public static BookPlateData Of(NationAnnals annals)
    {
        if (annals == null || annals.Reigns.Count == 0) return null;
        var data = new BookPlateData { Realm = Clean(annals.Name), Fallen = annals.Fallen != null, Peak = annals.Peak, Age = annals.Age };
        AnnalsReign last = annals.Reigns[annals.Reigns.Count - 1];
        Kingdom core = annals.Kingdom?.data != null && !annals.Kingdom.isRekt() ? annals.Kingdom : null;
        // 一样取不到不连累别的(缺了只是少一页)
        Try("国号", () =>
        {
            data.Short = Dynasty(last);
            data.Era = Clean(last.Era);
            data.House = last.Record?.is_republic == true ? "" : Clean(last.Identity?.surname ?? last.Record?.royal_surname);
            data.Capital = Clean(core?.capital?.data != null ? core.capital.GetCityName() : annals.Fallen?.capital);
            if (core == null) return;
            data.Date = Clean(core.GetEmpire() is { } empire && !empire.isRekt() ? empire.GetYearNameWithTime() : "");
        });
        Try("历代", () => FillReigns(data, annals));
        Try("国旗", () =>
        {
            FlagImage badge = core != null ? KingdomFlagSystem.BadgeImageOf(core) : KingdomFlagSystem.BadgeImageOf(last.Flag);
            data.Badge = Cut(badge);
            if (badge != null && badge.Width == badge.Height)
            {
                data.BadgePixels = badge.Rgba;
                data.BadgeSize = badge.Width;
            }
            data.Flag = Cut(core != null ? KingdomFlagSystem.FlagImageOf(core) : KingdomFlagSystem.FlagImageOf(last.Flag));
        });
        byte[] ground = null;
        Try("地形", () => ground = Terrain());
        if (core != null && ground != null) Try("舆图", () => FillMap(data, annals, core, ground));
        if (annals.EmpireId >= 0L && ground != null) Try("历朝疆域", () => FillLands(data, annals, core, ground));
        Try("人物", () => FillKin(data, annals, core));
        return data;
    }

    private static void Try(string what, Action fill)
    {
        try
        {
            fill();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 书册图页 {what}: {exception.Message}");
        }
    }

    private static string Clean(string text) => BookEpub.Plain(text ?? "");
    private static string Dynasty(AnnalsReign reign) => Clean((reign.Dynasty ?? "").TrimStart('\u0001'));

    // ───────── 历代 ─────────
    private static void FillReigns(BookPlateData data, NationAnnals annals)
    {
        var flags = new Dictionary<FlagEntry, PlateImage>();
        foreach (AnnalsReign reign in annals.Reigns)
        {
            var made = new PlateReign
            {
                Title = Clean(reign.Current && string.IsNullOrEmpty(reign.Record?.miaohao_name) ? LM.Get("nation_wiki_fact_ruler_now") : reign.Title), Name = Clean(reign.Name), Era = Clean(reign.Era),
                Relation = Clean(reign.Relation), Dynasty = Dynasty(reign), Years = reign.Years, Won = reign.Won, Lost = reign.Lost, Rebellions = reign.Rebellions,
                StartCities = reign.StartCities, EndCities = reign.EndCities, Current = reign.Current, Republic = reign.Record?.is_republic == true
            };
            if (made.Dynasty.Length == 0) made.Dynasty = data.Realm;
            if (reign.Flag != null)
            {
                if (!flags.TryGetValue(reign.Flag, out PlateImage flag))
                {
                    flags[reign.Flag] = flag = Cut(KingdomFlagSystem.FlagImageOf(reign.Flag));
                }
                made.Flag = flag;
            }
            if (reign.StartCities >= 0 && reign.To > reign.From)
            {
                made.Growth.Add((0f, reign.StartCities));
                foreach ((float at, int cities) in annals.Cities)
                    if (at > reign.From + 0.01f && at < reign.To - 0.01f) made.Growth.Add(((at - reign.From) / (reign.To - reign.From), cities));
                if (reign.EndCities >= 0) made.Growth.Add((1f, reign.EndCities));
            }
            data.Reigns.Add(made);
        }
    }

    // ───────── 旗徽 ─────────
    // 裁掉透明边存成 PNG
    internal static PlateImage Cut(FlagImage image)
    {
        if (image?.Rgba == null) return null;
        int w = image.Width, x0 = w, y0 = image.Height, x1 = -1, y1 = -1;
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < w; x++)
            {
                if (image.Rgba[(y * w + x) * 4 + 3] == 0) continue;
                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
            }
        if (x1 < x0) return null;
        int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
        var cut = new byte[cw * ch * 4];
        for (int y = 0; y < ch; y++) Array.Copy(image.Rgba, ((y0 + y) * w + x0) * 4, cut, y * cw * 4, cw * 4);
        return new PlateImage { Png = PngWriter.Encode(cut, cw, ch, 4), Width = cw, Height = ch };
    }

    // ───────── 舆图 ─────────
    // 逐格地形；世界没载好的返回空
    private static byte[] Terrain()
    {
        WorldTile[] tiles = World.world?.tiles_list;
        int width = MapBox.width;
        if (tiles == null || tiles.Length == 0 || width <= 0 || width * MapBox.height != tiles.Length) return null;
        var ground = new byte[tiles.Length];
        foreach (WorldTile tile in tiles)
        {
            TileTypeBase type = tile?.main_type ?? (TileTypeBase)tile?.Type;
            if (type == null) continue;
            ground[tile.y * width + tile.x] = type.liquid && !type.lava ? BookAtlas.Water : type.mountains || type.id != null && type.id.Contains("summit") ? BookAtlas.Mountain : BookAtlas.Land;
        }
        return ground;
    }

    // 一座城落城标的地方：离重心最近的本城区块
    private static (float x, float y)? SeatOf(City city)
    {
        List<TileZone> zones = city.zones.Where(zone => zone != null).ToList();
        if (zones.Count == 0) return null;
        double sx = zones.Average(zone => zone.x), sy = zones.Average(zone => zone.y);
        TileZone seat = zones.OrderBy(zone => (zone.x - sx) * (zone.x - sx) + (zone.y - sy) * (zone.y - sy)).First();
        return ((seat.x + 0.5f) * BookAtlas.Zone, (seat.y + 0.5f) * BookAtlas.Zone);
    }

    // 对得上六成以上的城才画，免得画出残缺的疆域
    private const float LandMatched = 0.6f;

    // 历朝疆域(用户 2026-12-25 "每一任皇帝在位时期的版图也没有画出来")：史册里每件事都带着当时的城单，取即位时与末了的两份比
    private static void FillLands(BookPlateData data, NationAnnals annals, Kingdom core, byte[] ground)
    {
        var cities = new List<City>();
        var towns = new List<BookTerritory.Town>();
        foreach (City city in World.world.cities)
        {
            if (city?.data == null || city.isRekt() || city.zones == null || SeatOf(city) is not { } seat) continue;
            var town = new BookTerritory.Town { Full = city.name ?? "", X = seat.x, Y = seat.y };
            foreach (string name in new[] { city.name, city.GetCityName(), city.GetOrCreate().core_name }.Concat(city.GetOrCreate().name_history?.Values ?? Enumerable.Empty<string>()))
                if (!string.IsNullOrWhiteSpace(name)) town.Names.Add(BookTerritory.Bare(name));
            cities.Add(city);
            towns.Add(town);
        }
        int width = MapBox.width, height = MapBox.height, zones = width / BookAtlas.Zone;
        var everywhere = new short[zones * (height / BookAtlas.Zone)];
        for (int i = 0; i < everywhere.Length; i++) everywhere[i] = -1;
        BookAtlas shared = null;
        int left = ScribeArchive.Rules.epub_maps;
        List<string> before = null;
        for (int i = 0; i < annals.Reigns.Count && i < data.Reigns.Count; i++)
        {
            AnnalsReign reign = annals.Reigns[i];
            List<List<string>> told = (reign.Record?.descriptions ?? new List<HistoryDescription>()).Select(item => item?.cities).Where(list => list is { Count: > 0 }).ToList();
            List<string> start = reign.Record?.initial_cities is { Count: > 0 } first ? first : before ?? told.FirstOrDefault();
            List<string> end = reign.Current && core?.GetEmpire() is { } empire ? empire.cities_list.Select(city => city.name).ToList() : told.LastOrDefault();
            before = end ?? before;
            if (end == null || end.Count == 0 || left <= 0) continue;
            start ??= end;
            HashSet<int> now = BookTerritory.Match(end, towns), then = BookTerritory.Match(start, towns);
            if (now.Count < end.Count * LandMatched) continue;
            var owner = new short[everywhere.Length];
            for (int at = 0; at < owner.Length; at++) owner[at] = -1;
            void Lay(int town, short mark)
            {
                foreach (TileZone zone in cities[town].zones)
                {
                    int at = zone == null ? -1 : zone.y * zones + zone.x;
                    if (at < 0 || at >= owner.Length) continue;
                    owner[at] = mark;
                    everywhere[at] = 0;
                }
            }
            foreach (int town in then) if (!now.Contains(town)) Lay(town, 2);
            foreach (int town in now) Lay(town, (short)(then.Contains(town) ? 0 : 1));
            shared = shared == null ? new BookAtlas(width, height, ground, owner, null) : shared.With(owner);
            var had = new HashSet<string>(start.Select(BookTerritory.Bare));
            var has = new HashSet<string>(end.Select(BookTerritory.Bare));
            int gained = has.Count(name => !had.Contains(name));
            var land = new PlateLand { Atlas = shared, Gained = gained, Kept = has.Count - gained, Lost = had.Count(name => !has.Contains(name)) };
            // 得失的城先标，其余挑地方大的
            foreach (int town in now.Concat(then).Distinct().OrderByDescending(town => now.Contains(town) != then.Contains(town)).ThenByDescending(town => cities[town].zones.Count).Take(40))
                land.Towns.Add(new PlateTown { Name = Clean(BookTerritory.Bare(cities[town].GetCityName())), X = towns[town].X, Y = towns[town].Y, Capital = reign.Current && cities[town] == core?.capital });
            data.Reigns[i].Land = land;
            left--;
        }
        if (shared != null) data.LandView = shared.With(everywhere).Around(0, 0.5f, 0.8f);
    }

    private static void FillMap(BookPlateData data, NationAnnals annals, Kingdom core, byte[] ground)
    {
        int width = MapBox.width, height = MapBox.height, zones = width / BookAtlas.Zone;
        var owner = new short[zones * (height / BookAtlas.Zone)];
        var province = new short[owner.Length];
        for (int i = 0; i < owner.Length; i++) owner[i] = province[i] = -1;

        // 帝国的郡县、行省都算帝国的；王国的书只算它自己
        bool alone = annals.EmpireId < 0L;
        var realms = new Dictionary<(bool empire, long id), int>();
        var heads = new List<Kingdom>();
        var parts = new Dictionary<Kingdom, short>();
        var towns = new List<(City city, float x, float y, int people)>();
        foreach (City city in World.world.cities)
        {
            Kingdom kingdom = city?.kingdom;
            if (city?.data == null || city.isRekt() || city.zones == null || city.zones.Count == 0 || kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv()) continue;
            Empire empire = alone && kingdom == core ? null : kingdom.GetEmpire();
            if (empire?.data == null || empire.isRekt()) empire = null;
            (bool, long) key = empire != null ? (true, empire.data.id) : (false, kingdom.data.id);
            if (!realms.TryGetValue(key, out int realm))
            {
                realms[key] = realm = data.Polities.Count;
                data.Polities.Add(new PlatePolity { Name = Clean(empire != null ? empire.GetEmpireName() : kingdom.GetKingdomName()) });
                heads.Add(empire?.CoreKingdom ?? kingdom);
            }
            if (!parts.TryGetValue(kingdom, out short part)) parts[kingdom] = part = (short)parts.Count;
            data.Polities[realm].Cities++;
            bool own = alone ? kingdom == core : empire != null && empire.data.id == annals.EmpireId;
            if (own) data.Self = realm;
            foreach (TileZone zone in city.zones)
            {
                if (zone == null) continue;
                int at = zone.y * zones + zone.x;
                if (at < 0 || at >= owner.Length) continue;
                owner[at] = (short)realm;
                province[at] = part;
            }
            if (own && SeatOf(city) is { } seat) towns.Add((city, seat.x, seat.y, city.getPopulationPeople()));
        }
        if (data.Self < 0) return;
        data.Cities = data.Polities[data.Self].Cities;
        foreach ((City city, float x, float y, int _) in towns.OrderByDescending(town => town.city == core.capital).ThenByDescending(town => town.people).Take(60))
            data.Towns.Add(new PlateTown { Name = Clean(city.GetCityName()), X = x, Y = y, Capital = city == core.capital });
        data.Atlas = new BookAtlas(width, height, ground, owner, province);
        // 分省图：只留本国的，京畿打头，其余城多的在前
        List<Kingdom> members = towns.Select(town => town.city.kingdom).GroupBy(kingdom => kingdom).OrderByDescending(group => group.Key == core).ThenByDescending(group => group.Count()).Select(group => group.Key).ToList();
        if (members.Count > 1)
        {
            var order = new Dictionary<short, short>();
            foreach (Kingdom member in members)
            {
                order[parts[member]] = (short)data.Provinces.Count;
                (City city, float x, float y, int people) seat = towns.FirstOrDefault(town => town.city == member.capital);
                data.Provinces.Add(new PlateProvince
                {
                    Name = Clean(member.GetKingdomFullName()),
                    Seat = seat.city == null ? null : new PlateTown { Name = Clean(BookTerritory.Bare(seat.city.GetCityName())), X = seat.x, Y = seat.y, Capital = member == core }
                });
            }
            data.ProvinceAtlas = data.Atlas.With(owner.Select((realm, at) => realm == data.Self && order.TryGetValue(province[at], out short n) ? n : (short)-1).ToArray());
        }
        foreach (int realm in Enumerable.Range(0, data.Polities.Count).OrderByDescending(i => data.Polities[i].Cities).Take(Badges).Append(data.Self).Distinct())
            data.Polities[realm].Badge = realm == data.Self && data.Badge != null ? data.Badge : Cut(KingdomFlagSystem.BadgeImageOf(heads[realm]));
    }

    // ───────── 人物 ─────────
    // 当朝(亡国的取末主)的父母、妻妾、子女兄弟、恩怨
    private static void FillKin(BookPlateData data, NationAnnals annals, Kingdom core)
    {
        int at = annals.Reigns.FindLastIndex(reign => reign.Identity != null);
        if (at < 0) return;
        PersonalClanIdentity self = annals.Reigns[at].Identity;
        data.Center = Clean(self.name);
        data.CenterTitle = at < data.Reigns.Count ? data.Reigns[at].Title : "";
        data.CenterNote = at < data.Reigns.Count ? data.Reigns[at].Dynasty : "";
        var seen = new HashSet<long> { self.id };
        void Add(PersonalClanIdentity who, string note, PlateKin.Side side, PlateKin.Bond bond)
        {
            if (who == null || string.IsNullOrWhiteSpace(who.name) || !seen.Add(who.id)) return;
            data.Kin.Add(new PlateKin { Name = Clean(who.name), Note = Clean(note), Place = side, Tie = bond });
        }
        // 称谓后头带上封号、庙谥(弟陇王)
        string Styled(string relation, PersonalClanIdentity who)
        {
            string title = Clean(annals.Reigns.FirstOrDefault(reign => reign.Identity?.id == who?.id && !reign.Current)?.Title ?? who?.prince_title ?? "");
            return title.Length == 0 ? relation : OverallHelperFunc.JoinNameParts(relation, title);
        }
        PersonalClanIdentity father = Find(self.father), mother = Find(self.mother);
        Add(father, Styled(LM.Get("lineage_rel_father"), father), PlateKin.Side.Above, PlateKin.Bond.Blood);
        Add(mother, Styled(LM.Get("lineage_rel_mother"), mother), PlateKin.Side.Above, PlateKin.Bond.Blood);
        // 恩怨先记名分：宿敌里有自己兄弟的，画作仇怨
        foreach (PersonalTie tie in (self.ties ?? new List<PersonalTie>()).Where(tie => tie != null).OrderByDescending(tie => tie.kind == PersonalTieSystem.Rival).ThenByDescending(tie => tie.since).Take(Ties))
        {
            bool feud = tie.kind == PersonalTieSystem.Rival;
            string cause = !string.IsNullOrEmpty(tie.cause) && LM.Has("tie_cause_" + tie.cause) ? LM.Get("tie_cause_" + tie.cause) : LM.Get("life_tie_rival");
            Add(Find(tie.other), feud ? cause : LM.Get(tie.kind == PersonalTieSystem.Patron ? "life_tie_patron" : "life_tie_protege"), PlateKin.Side.Across, feud ? PlateKin.Bond.Feud : PlateKin.Bond.Favour);
        }
        if (annals.Reigns[at].Current && core?.GetEmpire() is { } empire && data.Kin.Count(kin => kin.Place == PlateKin.Side.Across) < Ties)
            Add(FavouriteSystem.Person(empire).Identity, LM.Get("law_scale_role_favourite"), PlateKin.Side.Across, PlateKin.Bond.Favour);
        Add(Find(self.lover.identity), LM.Get("annals_consort"), PlateKin.Side.Beside, PlateKin.Bond.Marriage);
        foreach ((long _, long id) in self.concubines ?? new List<(long, long)>())
            if (data.Kin.Count(kin => kin.Place == PlateKin.Side.Beside) < Consorts) Add(Find(id), LM.Get("clan_rel_consort"), PlateKin.Side.Beside, PlateKin.Bond.Marriage);
        // 有封号的、在世的在前
        IEnumerable<PersonalClanIdentity> Order(IEnumerable<PersonalClanIdentity> people) =>
            people.Where(person => person != null).OrderByDescending(person => !string.IsNullOrWhiteSpace(person.prince_title)).ThenByDescending(person => person.is_alive).ThenBy(LineageTree.Birth);
        List<PersonalClanIdentity> children = Order(SpecificClanManager.getChildren(self).Select(pair => pair.Item2)).ToList();
        List<PersonalClanIdentity> siblings = Order(SpecificClanManager.GetSiblingsWithRelation(self).Select(pair => pair.Item2)).ToList();
        int room = Kinsmen, young = Math.Min(children.Count, Math.Max(2, room - siblings.Count));
        foreach (PersonalClanIdentity child in children.Take(young)) Add(child, Styled(LineageTree.KinTerm(self, child), child), PlateKin.Side.Below, PlateKin.Bond.Blood);
        foreach (PersonalClanIdentity sibling in siblings)
            if (data.Kin.Count(kin => kin.Place == PlateKin.Side.Below) < room) Add(sibling, Styled(LineageKinship.Term(self, sibling), sibling), PlateKin.Side.Below, PlateKin.Bond.Blood);
    }

    private static PersonalClanIdentity Find(long id) => id > 0 ? SpecificClanManager.getPerson(id) : null;
}
