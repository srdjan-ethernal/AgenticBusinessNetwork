using System.Text.RegularExpressions;
using Agentic.Api.Domain;

namespace Agentic.Api.Services;

/// <summary>Reads a plain message into Business Intent fields with fixed rules, so that a message written like any
/// other message can be weighed by the recipient's agent. English, with the most common Serbian business words.
/// Mirrors E.parseText in js/engine.js; nothing here is a decision.</summary>
public static partial class TextIntent
{
    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private static readonly (string cat, Regex re)[] Categories =
    [
        ("purchase", new(@"\b(quotes?|quotation|price list|prices|order(ing)?|buy(ing)?|purchas\w*|we need|need \d+|supply|supplier|deliver(y|ed)? by|samples?|rfq|tender|ponudu|cenovnik|kupi(ti|li|mo)|naru(č|c)\w*|nabav\w*|potrebn\w*)\b", O)),
        ("fundraising", new(@"\b(investors?|investment|invest(ing)?|funding|loans?|rais(e|es|ing)|pre-?seed|series [abc]|valuation|equity stake|cap table|funding round|investicij\w*|investitor\w*)\b", O)),
        ("sales", new(@"\b(our (platform|product|solution|tool|software|services?)|demo|pricing|free trial|book a (call|demo)|quick call|synerg\w*|unlock\w*|boost\w*|10x|3x|special offer|discount|promotion|popust\w*|akcija|na(š|s)\w* (proizvod\w*|uslug\w*|platform\w*)|nudimo)\b", O)),
        ("recruiting", new(@"\b(hiring|role|position|candidate|recruit\w*|compensation|salary|vacanc\w*|head of|job|cv|resume|zapo(š|s)ljava\w*|radno mesto|plata|posao)\b", O)),
        ("partnership", new(@"\b(partner(ship)?s?|co-?market\w*|collaborat\w*|resell\w*|distribut\w*|joint offer|together we|saradnj\w*|partner\w*)\b", O)),
        ("press", new(@"\b(journalist|reporter|story|article|on (the )?record|press|newsletter|quote from you|feature|novinar\w*|intervju)\b", O)),
        ("advisory", new(@"\b(podcast|advice|advis(e|or|ory)|consult\w*|mentor\w*|interview|episode|guest|opinion|savet\w*|mi(š|s)ljenje)\b", O)),
        ("event", new(@"\b(events?|fair|expo|conference|summit|panel|speak(er|ing)?|talk|workshop|webinar|festival|booth|sajam|konferencij\w*|doga(đ|dj)\w*)\b", O)),
        ("intro", new(@"\b(intro(duce|duction|s)?|connect (you|me) with|upozna\w*)\b", O)),
    ];

    private static readonly (string tag, Regex re)[] Topics =
    [
        ("Hospitality & tourism", new(@"\b(hotel\w*|hostels?|tourism|tourists?|travel agenc\w*|guest ?houses?|resorts?|turiz\w*)\b", O)),
        ("Food & drink", new(@"\b(restaurants?|restoran\w*|caf(e|é)s?|bakery|bakeries|food|catering|coffee|wine|drinks?|beverages?)\b", O)),
        ("Retail & e-commerce", new(@"\b(shops?|stores?|retail\w*|e-?commerce|online shop|webshop|prodavnic\w*)\b", O)),
        ("Manufacturing", new(@"\b(manufactur\w*|factory|factories|production line|machin\w*|cnc|textiles?|fabrik\w*|proizvodnj\w*)\b", O)),
        ("Construction & real estate", new(@"\b(construction|real estate|renovation|architect\w*|property|properties|gra(đ|dj)evin\w*|nekretnin\w*)\b", O)),
        ("Transport & logistics", new(@"\b(logistic\w*|logistik\w*|transport\w*|deliveries|shipping|freight|warehouse\w*|trucks?)\b", O)),
        ("Technology & software", new(@"\b(software|softver\w*|apps?|saas|it services|websites?|developers?)\b", O)),
        ("AI & data", new(@"\b(ai|artificial intelligence|machine learning|analytics|data (science|platform))\b", O)),
        ("Agriculture", new(@"\b(farm\w*|agricultur\w*|crops?|harvest|orchards?|livestock|poljoprivred\w*)\b", O)),
        ("Energy & environment", new(@"\b(energy|solar|electricity|heating|recycl\w*|emissions|carbon)\b", O)),
        ("Finance & insurance", new(@"\b(bank\w*|loans?|insurance|payments?|crypto|fintech|apy|yield)\b", O)),
        ("Legal & accounting", new(@"\b(lawyers?|legal|accountants?|accounting|bookkeeping|tax(es)?)\b", O)),
        ("Consulting & business services", new(@"\b(consult\w*|office supplies|cleaning|outsourc\w*|business services)\b", O)),
        ("Marketing & advertising", new(@"\b(marketing\w*|advertis\w*|seo|social media|branding|lead gen\w*)\b", O)),
        ("Media & creative", new(@"\b(design(ers)?|photograph\w*|video|magazine|newsletter|podcast|journalis\w*)\b", O)),
        ("Health & wellness", new(@"\b(health\w*|clinic\w*|patients?|doctors?|fitness|wellness|pharma\w*)\b", O)),
        ("Education & training", new(@"\b(schools?|training|courses?|education|students?)\b", O)),
        ("HR & staffing", new(@"\b(staffing|hr|human resources|recruit\w*)\b", O)),
        ("Fashion & beauty", new(@"\b(fashion|clothing|beauty|cosmetics|salons?|bed linen|posteljin\w*)\b", O)),
        ("Automotive", new(@"\b(cars?|vehicles?|automotive|garages?|tyres?|tires?)\b", O)),
        ("Import & export", new(@"\b(import\w*|export\w*|customs)\b", O)),
        ("Crafts & trades", new(@"\b(plumb\w*|electricians?|carpent\w*|craftsm\w*|repairs?)\b", O)),
        ("Nonprofit & public sector", new(@"\b(nonprofit|ngo|charity|municipal\w*|public sector|government)\b", O)),
    ];

    private const string Month = @"(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?";
    private static readonly (string type, Regex re)[] Evidence =
    [
        ("offer", new(@"\b(we offer|our (offer|services?|products?)|price list|from (€|\$)\s?\d|per (month|hour|piece|unit|night)|nudimo)\b", O)),
        ("need", new(@"\b(we need|i need|looking for|need \d+|\d+\s?(pcs|pieces|units|sets|kg|tons?|rooms|liters?|litres?|kom(ada)?)|treba (mi|nam)|tra(ž|z)im\w*)\b", O)),
        ("budget", new(@"\b(budget|price range|bud(ž|z)et)\b|(€|\$)\s?\d[\d,.]*|\b\d[\d,.]*\s?(k\s)?(eur|euros?|evra|usd|rsd|dinar\w*)\b", O)),
        ("company", new(@"\b(we are an? [a-z]+ (company|business|firm|shop|agency)|our company|family business|since (19|20)\d\d|founded in|in business for|na(š|s)a firma)\b", O)),
        ("website", new(@"\b(www\.[a-z0-9-]+|https?:\/\/|[a-z0-9-]+\.(com|rs|net|org|io|eu)\b|portfolio)", O)),
        ("traction", new(@"(\d[\d,.]*\s?(k|m)?\s?(mrr|arr))|\b(mrr|arr|paying customers|regular customers|\d[\d,.]*\s?(users|customers|clients|pilots))\b", O)),
        ("deck", new(@"\b(deck|presentation|proposal|memo|one-?pager|brochure|catalog(ue)?)\b", O)),
        ("team", new(@"\b(co-?founders?|previously|we built|team of \d+|years of experience)\b", O)),
        ("icp", new(@"\b(used by|customers include|clients include|\d+ (companies|businesses|restaurants|hotels|shops|firms) (like|use|already))\b", O)),
        ("integration", new(@"\b(integrat(es|ion|ions)\s+with|works with (your|our))\b", O)),
        ("roi", new(@"(\b\d+\s?%|\b\d+x\b|\broi\b|\bsaves?\s+\d)", O)),
        ("reference", new(@"\b(reference|case study|customers include|clients include|we (supplied|delivered|worked) (for|with))\b", O)),
        ("comp", new(@"((€|\$)\s?\d+\s?(k|000))|\b(compensation|salary|pay|net (a|per) month|per hour|equity|plata)\b", O)),
        ("remote", new(@"\b(remote|hybrid|on-?site)\b", O)),
        ("teamstage", new(@"\b\d+\s(people|employees|staff|zaposlenih)\b", O)),
        ("audience", new(@"\b(audience|attendees|listeners|readers|subscribers|visitors|\d+ (members|companies|exhibitors))\b", O)),
        ("mutual_value", new(@"\b(for you|in return|mutual|both ways|two-way|you would get|we both)\b", O)),
        ("timeline", new(@"\b(" + Month + @"\s\d{1,2}|\d{1,2}(st|nd|rd|th)?\s" + Month + @")\b|\bq[1-4]\b|\bnext (week|month)\b|\bthis (week|season)\b", O)),
        ("topic", new(@"\b(about|topic|story on|feature on|discuss|questions? on|article on)\b", O)),
        ("time", new(@"\b\d+\s?(min|mins|minutes|minuta|hours?)\b", O)),
        ("fee", new(@"\b(paid|honorarium|fee|unpaid|honorar)\b", O)),
        ("confidentiality", new(@"\b(nda|confidential|off the record)\b", O)),
        ("outlet", new(@"\b(for|at)\s+(the\s+)?[a-z]+\s+(weekly|daily|times|journal|news|wire|review|post|magazine)\b", O)),
        ("deadline", new(@"\b(deadline|by (tomorrow|monday|tuesday|wednesday|thursday|friday|eod|end of day|the end of)|by \d{1,2}(st|nd|rd|th)?\s" + Month + @"|by " + Month + @"\s\d{1,2})", O)),
        ("context", new(@"\b(suggested|introduced|we met|mutual|referred|following our|recommended you|upoznali|preporu(č|c)\w*)\b", O)),
    ];

    [GeneratedRegex(@"\b(could|can|would|let'?s|request|looking for|raising|hiring|invite|asking|worth a|treba|tra(ž|z)im\w*|da li|mo(ž|z)ete)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ask();
    [GeneratedRegex(@"\b(urgent|asap|today|tomorrow|deadline|time-?sensitive|within \d+ hours?|hitno|danas|sutra)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Urgent();
    [GeneratedRegex(@"\b(\d+\s?min\w*|meet\w*|call|chat|coffee|sastan\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Meet();
    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")]
    private static partial Regex SentenceEnd();

    public static string Category(string text)
    {
        string cat = "other"; var best = 0;
        foreach (var (c, re) in Categories)
            if (re.Count(text) is var n && n > best) { best = n; cat = c; }
        return cat;
    }

    public static List<string> TopicsIn(string text, IReadOnlyList<string> known) =>
        Topics.Where(t => known.Contains(t.tag) && t.re.IsMatch(text)).Select(t => t.tag).Take(6).ToList();

    public static List<EvidenceItem> EvidenceIn(string text, Catalog catalog) =>
        Evidence.Where(e => catalog.Evidence.ContainsKey(e.type)).Select(e => (e.type, m: e.re.Match(text))).Where(x => x.m.Success)
            .Select(x => new EvidenceItem(x.type, "“" + SentenceAt(text, x.m.Index) + "”")).Take(12).ToList();

    private static string SentenceAt(string t, int i)
    {
        var a = i > 0 ? t.LastIndexOfAny(['.', '\n'], i - 1) + 1 : 0;
        var b = t.IndexOfAny(['.', '\n'], i);
        var s = t[a..(b < 0 ? t.Length : b + 1)].Trim();
        return s.Length > 90 ? s[..87].Trim() + "…" : s;
    }

    /// <summary>A whole message as a submission to <paramref name="address"/>.</summary>
    public static IntentSubmission Read(string text, string address, Catalog catalog, bool promotional)
    {
        var sentences = SentenceEnd().Split(text).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var objective = sentences.FirstOrDefault(s => s.Length > 12 && Ask().IsMatch(s)) ?? sentences.FirstOrDefault() ?? text;
        var cat = Category(text);
        return new IntentSubmission
        {
            Recipient = new SubmissionRecipient { AgentAddress = address },
            Intent = new SubmissionIntent
            {
                Category = cat,
                Objective = objective.Length > 200 ? objective[..199].TrimEnd() + "…" : objective,
                RequestedAction = Meet().IsMatch(text) ? "meet" : cat == "purchase" ? "quote" : "reply",
                Topics = TopicsIn(text, catalog.Topics),
                Urgency = Urgent().IsMatch(text) ? "time_sensitive" : "normal",
            },
            FitEvidence = EvidenceIn(text, catalog).Select(e => new SubmissionEvidence { Type = e.Type, Value = e.Value }).ToList(),
            Message = text,
            Promotional = promotional,
        };
    }
}
