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
// 历代疆域没有存过，舆图只有导出时的样子；已亡的国没有舆图。要读世界对象，只在主线程调
public static class BookPlateSource
{
    // 帝国的人物图上各边至多几位
    private const int Consorts = 3, Kinsmen = 4, Ties = 4, Badges = 8;

    // 书籍样式按文化的谱系；取不到文化的用华夏的
    public static BookStyle StyleOf(string culture) => BookStyle.Of(CultureDoctrines.SetOf(culture));

    public static BookPlateData Of(NationAnnals annals)
    {
        if (annals == null || annals.Reigns.Count == 0) return null;
        var data = new BookPlateData { Realm = Clean(annals.Name), Fallen = annals.Fallen != null, Peak = annals.Peak };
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
        if (core != null) Try("舆图", () => FillMap(data, annals, core));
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
                StartCities = reign.StartCities, EndCities = reign.EndCities, Republic = reign.Record?.is_republic == true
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
    private static PlateImage Cut(FlagImage image)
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
    private static void FillMap(BookPlateData data, NationAnnals annals, Kingdom core)
    {
        WorldTile[] tiles = World.world?.tiles_list;
        if (tiles == null || tiles.Length == 0) return;
        int width = MapBox.width, height = MapBox.height, zones = width / BookAtlas.Zone;
        if (width <= 0 || width * height != tiles.Length) return;
        var ground = new byte[tiles.Length];
        foreach (WorldTile tile in tiles)
        {
            TileTypeBase type = tile?.main_type ?? (TileTypeBase)tile?.Type;
            if (type == null) continue;
            ground[tile.y * width + tile.x] = type.liquid && !type.lava ? BookAtlas.Water : type.mountains || type.id != null && type.id.Contains("summit") ? BookAtlas.Mountain : BookAtlas.Land;
        }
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
            double sx = 0d, sy = 0d;
            foreach (TileZone zone in city.zones)
            {
                if (zone == null) continue;
                sx += zone.x;
                sy += zone.y;
                int at = zone.y * zones + zone.x;
                if (at < 0 || at >= owner.Length) continue;
                owner[at] = (short)realm;
                province[at] = part;
            }
            if (!own) continue;
            // 城标落在离重心最近的本城区块
            sx /= city.zones.Count;
            sy /= city.zones.Count;
            TileZone seat = city.zones.Where(zone => zone != null).OrderBy(zone => (zone.x - sx) * (zone.x - sx) + (zone.y - sy) * (zone.y - sy)).FirstOrDefault();
            if (seat != null) towns.Add((city, (seat.x + 0.5f) * BookAtlas.Zone, (seat.y + 0.5f) * BookAtlas.Zone, city.getPopulationPeople()));
        }
        if (data.Self < 0) return;
        data.Cities = data.Polities[data.Self].Cities;
        foreach ((City city, float x, float y, int _) in towns.OrderByDescending(town => town.city == core.capital).ThenByDescending(town => town.people).Take(60))
            data.Towns.Add(new PlateTown { Name = Clean(city.GetCityName()), X = x, Y = y, Capital = city == core.capital });
        data.Atlas = new BookAtlas(width, height, ground, owner, province);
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
