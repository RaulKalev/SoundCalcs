using SoundCalcs.Domain;
using SoundCalcs.UI.ViewModels;

namespace SoundCalcs.Report
{
    /// <summary>Every text the report prints, in English or Estonian.</summary>
    public class ReportText
    {
        public readonly ReportLanguage Language;

        public ReportText(ReportLanguage language)
        {
            Language = language;
            bool et = language == ReportLanguage.Estonian;

            ReportTitle = et ? "Akustiline arvutusaruanne" : "Acoustic calculation report";
            ReportSubtitle = et ? "Helitugevus ja kõne arusaadavus (STI)" : "Sound pressure level and speech intelligibility (STI)";
            Contents = et ? "Sisukord" : "Contents";
            PageOf = et ? "Lk {0} / {1}" : "Page {0} of {1}";
            Project = et ? "Projekt" : "Project";
            ProjectNumber = et ? "Projekti number" : "Project number";
            Client = et ? "Tellija" : "Client";
            Company = et ? "Ettevõte" : "Company";
            Author = et ? "Koostaja" : "Prepared by";
            CheckedBy = et ? "Kontrollis" : "Checked by";
            Revision = et ? "Versioon" : "Revision";
            Date = et ? "Kuupäev" : "Date";
            Description = et ? "Kirjeldus" : "Description";
            Model = et ? "Mudel" : "Model";
            AreasInReport = et ? "Aruandes olevad alad" : "Areas in this report";
            CoverNote = et
                ? "Arvutatud SoundCalcs Revit lisandmooduliga. Tulemused on arvutuslikud ja sõltuvad sisestatud andmetest."
                : "Calculated with the SoundCalcs Revit plugin. Results are predictions and depend on the input data.";

            Summary = et ? "Kokkuvõte" : "Summary";
            SummaryIntro = et
                ? "Ruumide põhitulemused. Keskmine on punktide väärtuste aritmeetiline keskmine kuulaja kõrgusel."
                : "Main results per room. Means are arithmetic means of the grid values at listener height.";
            Area = et ? "Ala" : "Area";
            Room = et ? "Ruum" : "Room";
            FloorArea = et ? "Pind m²" : "Area m²";
            Volume = et ? "Maht m³" : "Volume m³";
            Speakers = et ? "Kõlarid" : "Speakers";
            Points = et ? "Punktid" : "Points";
            Mean = et ? "Keskmine" : "Mean";
            Min = "Min";
            Max = "Max";
            Spread = et ? "Hajuvus" : "Spread";
            P10 = "P10";
            P90 = "P90";
            Result = et ? "Tulemus" : "Result";
            Pass = et ? "Vastab" : "Pass";
            Fail = et ? "Ei vasta" : "Fail";
            NotAssessed = et ? "Ei hinnatud" : "Not assessed";
            NoCriteria = et ? "Nõudeid pole" : "No requirements";
            StiClass = et ? "STI klass" : "STI class";
            Rt60At500 = et ? "T60 500 Hz" : "RT60 500 Hz";
            AreaSummaryLine = et
                ? "{0} ruumi: {1} vastab, {2} ei vasta, {3} hindamata."
                : "{0} rooms: {1} pass, {2} fail, {3} not assessed.";
            AreaSummaryLineOne = et
                ? "1 ruum: {1} vastab, {2} ei vasta, {3} hindamata."
                : "1 room: {1} pass, {2} fail, {3} not assessed.";

            AreaHeading = et ? "Ala: {0}" : "Area: {0}";
            Level = et ? "Korrus" : "Level";
            Calculated = et ? "Arvutatud" : "Calculated";
            Quality = et ? "Arvutuse täpsus" : "Calculation quality";
            QualityDraft = et ? "Kiire (ilma teise järgu ja lae/põranda peegeldusteta)" : "Quick preview (no second-order or floor/ceiling reflections)";
            QualityFull = et ? "Täielik" : "Full";
            Receivers = et ? "Arvutuspunkte" : "Receiver points";
            RoomsCount = et ? "Ruume" : "Rooms";
            SpeakerLine = et ? "Kõlariliin" : "Speaker line";
            LineBoth = et ? "Mõlemad (A ja B)" : "Both (A and B)";
            Outdated = et
                ? "Tähelepanu: ala sisendeid või arvutusmeetodit on pärast arvutust muudetud. Tulemused ei pruugi kehtida — arvuta ala uuesti."
                : "Note: this area's inputs or the calculation method changed after it was calculated. The results may be out of date; run the area again.";
            NotCalculated = et ? "Ala pole arvutatud." : "This area has not been calculated.";
            Notes = et ? "Märkused" : "Notes";
            PlanCaption = et ? "{0} kuulaja kõrgusel {1:0.0#} m. Arvutuspunktid iga {2:0.##} m järel." : "{0} at listener height {1:0.0#} m. Calculated points every {2:0.##} m.";

            Inputs = et ? "Lähteandmed" : "Inputs";
            GridSpacing = et ? "Arvutusvõrgu samm" : "Grid spacing";
            ReceiverHeight = et ? "Kuulaja kõrgus" : "Listener height";
            BoundaryOffset = et ? "Kaugus piirist" : "Offset from boundary";
            Temperature = et ? "Temperatuur" : "Temperature";
            Humidity = et ? "Suhteline niiskus" : "Relative humidity";
            Occupants = et ? "Inimeste arv" : "Occupants";
            FloorFinish = et ? "Põrandakate" : "Floor finish";
            CeilingFinish = et ? "Laepind" : "Ceiling finish";
            Rt60Mode = et ? "Järelkõlaaeg" : "Reverberation time";
            Rt60PerRoom = et ? "hinnatud iga ruumi geomeetriast ja materjalidest" : "estimated per room from its geometry and materials";
            Rt60Global = et ? "sisestatud väärtused (kõik ruumid)" : "entered values (all rooms)";
            SpeechSpectrum = et ? "STI testsignaal" : "STI test signal";
            SpeechMale = et ? "IEC 60268-16:2020 meeshääl" : "IEC 60268-16:2020 male speech";
            RoomShapeModel = et ? "Ruumikuju mudel" : "Room shape model";
            On = et ? "sees" : "on";
            Off = et ? "väljas" : "off";
            Band = et ? "Oktaavriba" : "Octave band";
            BackgroundNoise = et ? "Taustamüra dB" : "Background noise dB";
            Rt60 = et ? "Järelkõlaaeg T60 s" : "Reverberation RT60 s";
            BandsCaption = et ? "Sagedusribade andmed" : "Per-band data";

            Walls = et ? "Seinad" : "Walls";
            LineStyle = et ? "Joonestiil" : "Line style";
            WallType = et ? "Seinatüüp" : "Wall type";
            Stc = "STC / Rw";
            OwnInsulation = et ? "sisestatud väärtused" : "entered values";
            InsulationCaption = et ? "Seinte heliisolatsioon R laboris, dB" : "Laboratory sound insulation R of the walls, dB";
            Surface = et ? "Pind" : "Surface";
            Height = et ? "Kõrgus" : "Height";
            Segments = et ? "Lõike" : "Segments";
            Length = et ? "Pikkus" : "Length";
            FullHeight = et ? "täiskõrgus" : "full";
            Obstacle = et ? "takistus" : "obstacle";
            NoWalls = et ? "Seinu pole." : "No walls.";

            SpeakerTypes = et ? "Kõlaritüübid" : "Speaker types";
            SpeakerPositions = et ? "Kõlarite asukohad" : "Speaker positions";
            FamilyType = et ? "Perekond : tüüp" : "Family : type";
            Count = et ? "Arv" : "Count";
            Profile = et ? "Profiil" : "Profile";
            OnAxisLevel = et ? "Tase 1 m" : "Level at 1 m";
            Coverage = et ? "Kattenurk" : "Coverage";
            Response = et ? "Sagedusvastus" : "Response";
            ProfileOmni = et ? "Ümarsuunaline" : "Omnidirectional";
            ProfileCone = et ? "Laekõlar (koonus)" : "Ceiling (cone)";
            ProfileWall = et ? "Seinakõlar" : "Wall-mounted";
            ProfileGll = et ? "Üldine koonus (GLL faili ei loeta)" : "Generic cone (GLL file not read)";
            ProfilePolar = et ? "polaartabel" : "polar table";
            Datasheet = et ? "andmeleht" : "datasheet";
            Id = "ID";
            Type = et ? "Tüüp" : "Type";
            Aim = et ? "Suund" : "Aim";
            Down = et ? "alla" : "down";
            Up = et ? "üles" : "up";
            Line = et ? "Liin" : "Line";
            SpeakerTableNote = et
                ? "X ja Y on projekti koordinaadid meetrites; kõrgus on korruse kohal. Suund 0° = +X, vastupäeva."
                : "X and Y are project coordinates in metres; height is above the level. Aim 0° = +X, counter-clockwise.";
            SuggestedSpeakersNote = et
                ? "Ilma ID-ta kõlarid on tarkvara pakutud asukohad; Reviti mudelis neid ei ole."
                : "Speakers without an ID are positions suggested by the software; they are not in the Revit model.";
            NoSpeakers = et ? "Kõlareid pole." : "No speakers.";
            SpeakerDataCaption = et ? "Kõlarite andmed" : "Speaker data";
            Product = et ? "Toode" : "Product";
            DataSource = et ? "Andmete allikas" : "Data source";
            ValuesChanged = et ? "väärtusi on projektis muudetud" : "values changed in the project";
            NoProduct = et ? "toodet pole valitud" : "no product chosen";

            RoomResults = et ? "Ruumide tulemused" : "Room results";
            SmallRooms = et ? "Väikesed ruumid" : "Small rooms";
            RoomsWithoutSpeakers = et ? "Kõlariteta ruumid" : "Rooms without speakers";
            SmallRoomsAndNoSpeakers = et ? "Väikesed ja kõlariteta ruumid" : "Small rooms and rooms without speakers";
            SmallRoomsIntro = et ? "Väike on kuni {0:0.#} m² ruum." : "Small rooms are those of up to {0:0.#} m².";
            SmallRoomsRed = et ? "Punane väärtus ei vasta veeru päises olevale nõudele." : "A red value misses the requirement at the head of its column.";
            SmallRoomsGrey = et
                ? "Kõlariteta ruume ei hinnata: hall väärtus näitab teistest ruumidest kostvat heli."
                : "Rooms without speakers are not assessed: grey values are the sound that reaches them from other rooms.";
            CeilingShort = et ? "Lagi m" : "Ceiling m";
            NoiseShort = et ? "Müra dBA" : "Noise dBA";
            Rt60Short = et ? "T60\u00A0s 500\u00A0Hz" : "RT60\u00A0s 500\u00A0Hz";
            CeilingAssumedNote = et ? "Lae kõrgus on eeldatud." : "The ceiling height is assumed.";
            Ceiling = et ? "Lae kõrgus" : "Ceiling height";
            NoiseUsed = et ? "Taustamüra" : "Background noise";
            WholeArea = et ? "kogu ala" : "whole area";
            Enclosure = et ? "Seintega suletud" : "Enclosed by walls";
            Rt60Used = et ? "T60 (500 Hz)" : "RT60 (500 Hz)";
            Estimated = et ? "hinnatud" : "estimated";
            Entered = et ? "sisestatud" : "entered";
            Quantity = et ? "Suurus" : "Quantity";
            StiDistribution = et ? "STI jaotus punktide kaupa" : "STI distribution over the points";
            CriteriaHeading = et ? "Nõuete kontroll" : "Requirements check";
            Criterion = et ? "Nõue" : "Requirement";
            Target = et ? "Sihtväärtus" : "Target";
            Value = et ? "Väärtus" : "Value";
            ValueChart = et ? "Väärtuste kaart: {0}" : "Value chart: {0}";
            ValueChartCaption = et
                ? "{0} arvutuspunktides (samm {1:0.0#} m). Min ja max on märgitud. Loetavuse huvides on igas suunas näidatud iga {2}. punkt."
                : "{0} at the grid points (spacing {1:0.0#} m). Min and max are marked. To keep the numbers legible, one point in {2} is labelled in each direction.";
            ValueChartCaptionAll = et
                ? "{0} igas arvutuspunktis (samm {1:0.0#} m). Min ja max on märgitud."
                : "{0} at each grid point (spacing {1:0.0#} m). Min and max are marked.";
            Contributions = et ? "Kõlarite panus" : "Speaker contributions";
            ContributionsIntro = et
                ? "Iga kõlari tase (dBA) ruumi keskpunktile lähimas arvutuspunktis ({0:0.0}; {1:0.0}). Summa: {2:0.0} dBA."
                : "Level of each speaker (dBA) at the grid point nearest the room centre ({0:0.0}, {1:0.0}). Sum: {2:0.0} dBA.";
            ContributionsSkipped = et
                ? "Kõlarite panust ei arvutatud: kõlareid on üle {0}."
                : "Speaker contributions were not calculated: more than {0} speakers.";
            Share = et ? "Osakaal" : "Share";
            Speaker = et ? "Kõlar" : "Speaker";
            Distance = et ? "Kaugus" : "Distance";

            Criteria = et ? "Nõuded" : "Requirements";
            CriteriaIntro = et
                ? "Ruume hinnati järgmiste nõuete järgi. Väärtusi saab muuta iga projekti kohta."
                : "Rooms are judged against these requirements. The values can be changed per project.";
            CritStiMin = et ? "STI igas punktis" : "STI at every point";
            CritStiMean = et ? "Ruumi keskmine STI" : "Room average STI";
            CritSplSpread = et ? "SPL hajuvus ruumis (max − min)" : "SPL variation in the room (max − min)";
            CritSplMinA = et ? "Helitugevus igas punktis" : "Sound level at every point";
            CritSnr = et ? "Signaali ja müra suhe igas punktis" : "Signal-to-noise ratio at every point";
            ShortStiMin = "STI";
            ShortStiMean = et ? "Keskmine STI" : "Average STI";
            ShortSplSpread = et ? "Hajuvus" : "Variation";
            ShortSplMinA = et ? "Tase" : "Level";
            ShortSnr = et ? "Üle müra" : "Above noise";
            CritCoverage = et ? "Punktinõuded peavad kehtima {0:0} % punktides (halvimad {1:0} % jäetakse välja)." : "Point requirements must hold at {0:0} % of the points (the worst {1:0} % are left out).";
            CritSkipNoSpeakers = et ? "Kõlariteta ruume ei hinnata." : "Rooms without speakers are not assessed.";
            CritStandard = et
                ? "Vaikeväärtused järgivad häälteavitussüsteemide tava (EN 50849, IEC 60268-16)."
                : "The defaults follow common voice-alarm practice (EN 50849, IEC 60268-16).";
            StiScale = et ? "STI skaala (IEC 60268-16)" : "STI scale (IEC 60268-16)";

            Method = et ? "Arvutusmeetod" : "Calculation method";
            MethodParagraphs = et ? new[]
            {
                "Helirõhutase arvutatakse igas võrgupunktis oktaavribades 125 Hz – 8 kHz iga kõlari otsesest helist, peegeldustest ja hajusväljast. Kõlari suunavus tuleb koonusmudelist, andmelehe kattenurkadest (sammaskõlaritel eraldi horisontaalselt ja vertikaalselt) või mõõdetud polaartabelist; sagedusvastus kõlaritüübi seadetest.",
                "Peegeldused arvutatakse peegelallikate meetodiga: esimese järgu seinapeegeldused, täielikus režiimis ka teise järgu ning põranda- ja laepeegeldused. Iga tee läbib seinad nende heliisolatsiooniga oktaavribade kaupa (laboriväärtused, millest on kaudse heliülekande ja lekete tõttu lahutatud 5 dB) ning ekraanide servadel arvestatakse difraktsiooni (Kurze–Anderson / Maekawa).",
                "Hajusväli arvutatakse Barroni muudetud teooriaga iga ruumi mahu ja järelkõlaaja järgi. Täisnurksetes ruumides (≥ 90 % ümbritsevast ristkülikust) kasutatakse täielikus režiimis kastruumi peegelallikate võret. Ruumidevaheline heli: L2 = L1 − R + 10·log S/A2 (EN ISO 12354-1).",
                "Kõne edastusindeks STI arvutatakse IEC 60268-16:2020 kaudse meetodiga arvutatud impulsskaja modulatsiooni ülekandefunktsioonist, arvestades taustamüra, kuulmise maskeerimist ja kuulmisläve. C80 ja D50 arvutatakse 500 Hz ja 1 kHz ribadest.",
                "Õhu neeldumine arvestatakse ISO 9613-1 järgi temperatuuri ja niiskuse alusel. Järelkõlaaeg on kas sisestatud või hinnatud Eyringi valemiga ruumi pindade, materjalide, inimeste ja õhu neeldumise järgi.",
                "Tulemused on mudeli ennustused ja sõltuvad sisendandmete täpsusest (kõlarite andmed, materjalid, järelkõlaaeg, taustamüra). Kriitilistes ruumides soovitatakse tulemusi mõõtmisega kontrollida."
            } : new[]
            {
                "Sound pressure level is calculated at every grid point in the octave bands 125 Hz – 8 kHz from each speaker's direct sound, reflections and the diffuse field. Speaker directivity comes from a cone model, datasheet coverage angles (for column speakers separately in the horizontal and the vertical plane) or a measured polar table; the frequency response from the speaker type's settings.",
                "Reflections use the image-source method: first-order wall reflections, in Full quality also second-order and floor/ceiling reflections. Every path passes the walls it crosses with their sound insulation per octave band (laboratory values less 5 dB for flanking paths and leaks), and diffraction around the ends and over the top of screens is included (Kurze–Anderson / Maekawa).",
                "The diffuse field follows Barron's revised theory per room, from its volume and reverberation time. In Full quality, rooms that are (near-)rectangular (≥ 90 % of their fitted box) use a shoebox image-source lattice instead. Sound between rooms: L2 = L1 − R + 10·log S/A2 (EN ISO 12354-1).",
                "The Speech Transmission Index is calculated by the indirect method of IEC 60268-16:2020 from the modulation transfer function of the computed impulse response, with background noise, auditory masking and the reception threshold. C80 and D50 use the 500 Hz and 1 kHz bands.",
                "Air absorption follows ISO 9613-1 for the temperature and humidity. The reverberation time is either entered or estimated with Eyring's formula from the room's surfaces, materials, occupants and air absorption.",
                "Results are predictions of the model and depend on the accuracy of the input data (speaker data, materials, reverberation time, background noise). For critical rooms, verifying the results by measurement is recommended."
            };

            StiBad = et ? "Halb" : "Bad";
            StiPoor = et ? "Nõrk" : "Poor";
            StiFair = et ? "Rahuldav" : "Fair";
            StiGood = et ? "Hea" : "Good";
            StiExcellent = et ? "Väga hea" : "Excellent";
            OutsideRooms = et ? "Väljaspool ruume" : "Outside rooms";

            CriteriaPicture = et ? "Nõuded" : "Requirements";
            WholeFloor = et ? "Kogu ala" : "Whole area";
            OpenArea = et ? "Avatud ala" : "Open area";
            Change = et ? "Muutus" : "Change";
            To = et ? " kuni " : " to ";
            NeedsFormat = et ? "{0} {1}, vaja {2}" : "{0} {1}, needs {2}";
            LegendPass = et ? "Vastab nõuetele" : "Meets the requirements";
            LegendAllowedMiss = et ? "Alla piiri, lubatud osa" : "Below a limit, allowed share";
            LegendFail = et ? "Ei vasta nõuetele" : "Does not meet the requirements";
            LegendMiss = et ? "Alla piiri" : "Below a limit";
            LegendNotAssessed = et ? "Hindamata" : "Not assessed";
            SuggestedDots = et ? "Sinine täpp: soovitatud kõlar" : "Blue dot: suggested speaker";
            PointsEvery = et ? "Punktid iga {0:0.##} m järel" : "Points every {0:0.##} m";
        }

        public readonly string ReportTitle, ReportSubtitle, Contents, PageOf, Project, ProjectNumber, Client, Company, Author,
            CheckedBy, Revision, Date, Description, Model, AreasInReport, CoverNote;
        public readonly string Summary, SummaryIntro, Area, Room, FloorArea, Volume, Speakers, Points, Mean, Min, Max, Spread,
            P10, P90, Result, Pass, Fail, NotAssessed, NoCriteria, StiClass, Rt60At500, AreaSummaryLine, AreaSummaryLineOne;
        public readonly string AreaHeading, Level, Calculated, Quality, QualityDraft, QualityFull, Receivers, RoomsCount,
            SpeakerLine, LineBoth, Outdated, NotCalculated, Notes, PlanCaption;
        public readonly string Inputs, GridSpacing, ReceiverHeight, BoundaryOffset, Temperature, Humidity, Occupants, FloorFinish,
            CeilingFinish, Rt60Mode, Rt60PerRoom, Rt60Global, SpeechSpectrum, SpeechMale, RoomShapeModel, On, Off,
            Band, BackgroundNoise, Rt60, BandsCaption;
        public readonly string Walls, LineStyle, WallType, Stc, OwnInsulation, InsulationCaption, Surface, Height, Segments, Length, FullHeight, Obstacle, NoWalls;
        public readonly string SpeakerTypes, SpeakerPositions, FamilyType, Count, Profile, OnAxisLevel, Coverage, Response,
            ProfileOmni, ProfileCone, ProfileWall, ProfileGll, ProfilePolar, Datasheet, Id, Type, Aim, Down, Up, Line,
            SpeakerTableNote, SuggestedSpeakersNote, NoSpeakers, SpeakerDataCaption, Product, DataSource, ValuesChanged, NoProduct;
        public readonly string RoomResults, Ceiling, NoiseUsed, WholeArea, Enclosure, Rt60Used, Estimated, Entered, Quantity, StiDistribution,
            CriteriaHeading, Criterion, Target, Value, ValueChart, ValueChartCaption, ValueChartCaptionAll, Contributions,
            ContributionsIntro, ContributionsSkipped, Share, Speaker, Distance;
        /// <summary>The table of rooms without pages of their own (<see cref="SmallRoomTable"/>).</summary>
        public readonly string SmallRooms, RoomsWithoutSpeakers, SmallRoomsAndNoSpeakers, SmallRoomsIntro, SmallRoomsRed, SmallRoomsGrey,
            CeilingShort, NoiseShort, Rt60Short, CeilingAssumedNote;
        public readonly string Criteria, CriteriaIntro, CritStiMin, CritStiMean, CritSplSpread, CritSplMinA, CritSnr,
            ShortStiMin, ShortStiMean, ShortSplSpread, ShortSplMinA, ShortSnr, CritCoverage, CritSkipNoSpeakers, CritStandard, StiScale;
        public readonly string Method;
        public readonly string[] MethodParagraphs;
        public readonly string StiBad, StiPoor, StiFair, StiGood, StiExcellent, OutsideRooms;
        /// <summary>The plan that shows whether rooms meet the criteria, and the legends of all plans.</summary>
        public readonly string CriteriaPicture, NeedsFormat, LegendPass, LegendAllowedMiss, LegendFail, LegendMiss, LegendNotAssessed, PointsEvery, SuggestedDots, Change, To;
        /// <summary>The name of a floor that no walls divide.</summary>
        public readonly string WholeFloor;
        public readonly string OpenArea;

        /// <summary>IEC 60268-16 category name of an STI value.</summary>
        public string StiCategory(double sti) => StiCategoryName(Report.RoomStatisticsCalculator.StiCategory(sti));

        public string StiCategoryName(int category)
        {
            switch (category)
            {
                case 0: return StiBad;
                case 1: return StiPoor;
                case 2: return StiFair;
                case 3: return StiGood;
                default: return StiExcellent;
            }
        }

        /// <summary>Where a ceiling height came from, in a few words; empty when not recorded.</summary>
        public string CeilingSourceName(CeilingHeightSource? source)
        {
            bool et = Language == ReportLanguage.Estonian;
            switch (source)
            {
                case CeilingHeightSource.Entered: return et ? "sisestatud" : "entered";
                case CeilingHeightSource.ModelCeiling: return et ? "mudeli laest" : "ceiling in the model";
                case CeilingHeightSource.ModelSlab: return et ? "mudeli vahelaest või katusest" : "floor or roof above in the model";
                case CeilingHeightSource.RevitRoom: return et ? "Reviti ruumi kõrgus" : "Revit room height";
                case CeilingHeightSource.Speakers: return et ? "kõrgeima laekõlari järgi" : "from the highest ceiling speaker";
                case CeilingHeightSource.Assumed: return et ? "eeldus" : "assumed";
                default: return "";
            }
        }

        /// <summary>Where a ceiling's material came from, in a few words; empty when not recorded.</summary>
        public string CeilingSurfaceSourceName(CeilingSurfaceSource? source)
        {
            bool et = Language == ReportLanguage.Estonian;
            switch (source)
            {
                case CeilingSurfaceSource.Area: return et ? "valitud kogu alale" : "chosen for the whole area";
                case CeilingSurfaceSource.ModelSlab: return CeilingSourceName(CeilingHeightSource.ModelSlab);
                case CeilingSurfaceSource.RoomFinish: return et ? "Reviti ruumi laeviimistlus" : "ceiling finish of the Revit room";
                case CeilingSurfaceSource.ModelCeiling: return CeilingSourceName(CeilingHeightSource.ModelCeiling);
                case CeilingSurfaceSource.Entered: return et ? "valitud ruumile" : "chosen for the room";
                default: return "";
            }
        }

        /// <summary>The ceiling chosen for the area, and how many rooms it counted for.</summary>
        public string AreaCeiling(WallAbsorptionPreset surface, int used, int rooms)
        {
            bool et = Language == ReportLanguage.Estonian;
            if (rooms > 0 && used == 0) return et ? "igal ruumil oma" : "each room's own";
            return CeilingName(surface) + (used >= rooms ? "" : et ? $" ({used} ruumis {rooms}-st, teistel oma)" : $" (in {used} of {rooms} rooms, the others have their own)");
        }

        public string CeilingName(WallAbsorptionPreset surface)
        {
            if (Language == ReportLanguage.Estonian)
                switch (surface)
                {
                    case WallAbsorptionPreset.Drywall: return "Kipsplaat";
                    case WallAbsorptionPreset.PerforatedGypsum: return "Perforeeritud kipsplaat";
                    case WallAbsorptionPreset.Concrete: return "Betoon või krohv";
                    case WallAbsorptionPreset.AcousticTile: return "Akustiline ripplagi";
                    case WallAbsorptionPreset.MineralWoolTile: return "Akustiline ripplagi (A-klass)";
                    case WallAbsorptionPreset.AcousticPanel: return "Akustikapaneelid";
                    case WallAbsorptionPreset.WoodWool: return "TEP-plaat";
                    case WallAbsorptionPreset.WoodWoolOnMineralWool: return "TEP-plaat mineraalvillal";
                    case WallAbsorptionPreset.Wood: return "Puit";
                    case WallAbsorptionPreset.WoodSlats: return "Puitliistud mineraalvilla ees";
                    case WallAbsorptionPreset.Glass: return "Klaas";
                }
            return SurfaceMaterialCatalog.CeilingName(surface);
        }

        /// <summary>Name of a quantity with its unit, e.g. "SPL (dBA)".</summary>
        public string ModeName(VisualizationMode mode)
        {
            bool et = Language == ReportLanguage.Estonian;
            switch (mode)
            {
                case VisualizationMode.SPL: return et ? "Helirõhutase SPL (dB)" : "Sound pressure level SPL (dB)";
                case VisualizationMode.SPL_A: return et ? "A-korrigeeritud helitase (dBA)" : "A-weighted sound level (dBA)";
                case VisualizationMode.STI: return et ? "Kõne edastusindeks STI" : "Speech Transmission Index STI";
                case VisualizationMode.C80: return et ? "Selgus C80 (dB)" : "Clarity C80 (dB)";
                default:
                    int b = Visualization.HeatmapMath.GetOctaveBandIndex(mode);
                    return (et ? "SPL ribas " : "SPL at ") + OctaveBands.Labels[b] + " Hz (dB)";
            }
        }

        /// <summary>Short name of a quantity for table cells and legends, e.g. "dBA".</summary>
        public static string ModeShort(VisualizationMode mode)
        {
            switch (mode)
            {
                case VisualizationMode.SPL: return "SPL dB";
                case VisualizationMode.SPL_A: return "SPL dBA";
                case VisualizationMode.STI: return "STI";
                case VisualizationMode.C80: return "C80 dB";
                default: return "SPL " + OctaveBands.Labels[Visualization.HeatmapMath.GetOctaveBandIndex(mode)] + " Hz";
            }
        }

        /// <summary>Number format for a quantity (STI with two decimals, levels with one).</summary>
        public static string Format(VisualizationMode mode, double value) =>
            double.IsNaN(value) ? "–" : mode == VisualizationMode.STI
                ? value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
    }
}
