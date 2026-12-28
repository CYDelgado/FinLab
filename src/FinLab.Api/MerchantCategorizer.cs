using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace FinLab.Api;

public sealed record MerchantRule(string Key,string Kind,string Merchant,string CategoryId);
internal sealed record MerchantIdentity(string? Key,string? Label,string? BuiltInCategory,bool AiEligible);

/// <summary>Conservative, local-only merchant recognition. Rules are explicit opt-ins;
/// ordinary built-in matches are proposals, not financial facts.</summary>
public static partial class MerchantCategorizer
{
    // Ordered by specificity. Match complete leading tokens, never arbitrary substrings.
    private static readonly (string Alias,string Merchant,string Category)[] Brands=[
        ("CONTINENTE","Continente","groceries"),("CONTIN BOM DIA","Continente","groceries"),("PINGO DOCE","Pingo Doce","groceries"),("LIDL","Lidl","groceries"),
        ("ALDI","Aldi","groceries"),("AUCHAN","Auchan","groceries"),("MERCADONA","Mercadona","groceries"),
        ("INTERMARCHE","Intermarché","groceries"),("REPSOL","Repsol","fuel"),("GALP","Galp","fuel"),
        ("CEPSA","Cepsa","fuel"),("BP","BP","fuel"),("PRIO","Prio","fuel"),
        ("VIA VERDE","Via Verde","tolls-parking"),("CARRIS","Carris","public-transport"),("METROPOLITANO DE LISBOA","Metro Lisboa","public-transport"),
        ("NAVEGANTE","Navegante","public-transport"),("CP COMBOIOS","CP","rail-coach"),("REDE EXPRESSOS","Rede Expressos","rail-coach"),
        ("FLIXBUS","FlixBus","rail-coach"),("FERTAGUS","Fertagus","rail-coach"),("UBER TRIP","Uber","taxi-rideshare"),("BOLT RIDE","Bolt","taxi-rideshare"),
        ("BOOKING COM","Booking.com","accommodation"),("AIRBNB","Airbnb","accommodation"),("IBIS","Ibis","accommodation"),
        ("MARRIOTT","Marriott","accommodation"),("HILTON","Hilton","accommodation"),("PESTANA","Pestana","accommodation"),("VILA GALE","Vila Galé","accommodation"),
        ("TAP AIR PORTUGAL","TAP Air Portugal","flights"),("RYANAIR","Ryanair","flights"),("EASYJET","EasyJet","flights"),
        ("EUROPCAR","Europcar","car-rental"),("HERTZ","Hertz","car-rental"),
        ("UBER EATS","Uber Eats","takeaway"),("GLOVO","Glovo","takeaway"),("MCDONALDS","McDonald's","dining"),
        ("MCDONALD S","McDonald's","dining"),("BURGER KING","Burger King","dining"),
        ("VODAFONE","Vodafone","telecom"),("MEO","MEO","telecom"),("NOS COMUNICACOES","NOS","telecom"),
        ("EDP COMERCIAL","EDP","electricity"),("EDP","EDP","electricity"),("ENDESA","Endesa","electricity"),
        ("DECATHLON","Decathlon","sports"),("SPORT ZONE","Sport Zone","sports"),
        ("NETFLIX","Netflix","subscriptions"),("SPOTIFY","Spotify","subscriptions"),("DISNEY PLUS","Disney+","subscriptions"),
        ("FARMACIA","Farmácia","pharmacy"),("HOSPITAL DA LUZ","Hospital da Luz","medical-dental"),
        ("LEROY MERLIN","Leroy Merlin","home-maintenance"),("IKEA","IKEA","home-furnishings"),("FNAC","FNAC","shopping")
    ];
    [GeneratedRegex(@"\b(?:TRF|TRANSFER|TRANSF|TRANSFERENCIA|TRANSFERENCIAS|TRANSFERIDO|TRANSFERRED|SEPA|P2P|INTRAB|MB WAY|MBWAY|TOP UP|TOPUP|CARREGAMENTO|LEV ATM|LEVANTAMENTO|CASH WITHDRAWAL|ATM|DEPOSITO|DEP NUM|IBAN|CURRENCY EXCHANGE|PAG SERV)\b",RegexOptions.CultureInvariant)]
    private static partial Regex TransferLike();
    [GeneratedRegex(@"^(?:(?:PAG BXVAL|PAGAMENTO CARTAO|COMPRA MB CARTAO|COMPRA CARTAO|COMPRA MB|COMPRA|CARD PAYMENT|CARD PURCHASE AT|CARD PURCHASE|POS PURCHASE|POS|COBRANCA SDD|DD|DIRECT DEBIT|PAGAMENTO|PAG)\s+)",RegexOptions.CultureInvariant)]
    private static partial Regex PurchasePrefix();
    [GeneratedRegex(@"^(?:\d{3,5}\s+)+",RegexOptions.CultureInvariant)]
    private static partial Regex CardNumber();
    [GeneratedRegex(@"\b(?:CONTACTLESS|SEM CONTACTO)\b",RegexOptions.CultureInvariant)]
    private static partial Regex Contactless();
    [GeneratedRegex(@"[^A-Z0-9]+",RegexOptions.CultureInvariant)]
    private static partial Regex NonToken();
    [GeneratedRegex(@"\d{4,}|\b[A-Z]{2}\d{2}[A-Z0-9 ]{12,34}\b|@",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Sensitive();
    private static string Normalize(string description)
    {
        var b=new StringBuilder();
        foreach(char ch in description.Normalize(NormalizationForm.FormD))
            if(CharUnicodeInfo.GetUnicodeCategory(ch)!=UnicodeCategory.NonSpacingMark)b.Append(char.ToUpperInvariant(ch));
        return NonToken().Replace(b.ToString()," ").Trim();
    }
    private static bool Starts(string words,string prefix)=>words==prefix||words.StartsWith(prefix+" ",StringComparison.Ordinal);
    private static string Key(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("v1:"+value))).ToLowerInvariant();
    internal static MerchantIdentity Identify(string description,string kind)
    {
        // Unusable OCR/Unicode or very long descriptions must never break an otherwise valid import.
        if(description.Length>1000)return new(null,null,null,false);
        string text;
        try{text=Normalize(description);}catch(ArgumentException){return new(null,null,null,false);}
        if(text.Length==0||TransferLike().IsMatch(text)||Starts(text,"TO")||Starts(text,"FROM")||Starts(text,"SENT TO")||Starts(text,"RECEIVED FROM"))return new(null,null,null,false);
        if(kind=="credit")
        {
            string? category=Starts(text,"REFUND")||Starts(text,"REEMBOLSO")||Starts(text,"DEVOLUCAO")?"refund":
                Starts(text,"SALARIO")||Starts(text,"VENCIMENTO")||Starts(text,"SALARY")?"salary":
                Starts(text,"JUROS")||Starts(text,"INTEREST")?"interest":null;
            return new(null,null,category,true);
        }
        if(kind!="debit")return new(null,null,null,false);
        // Strip a known payment prefix and a masked/short card suffix, not arbitrary merchant tokens.
        var prefix=PurchasePrefix().Match(text);var merchant=prefix.Success?CardNumber().Replace(text[prefix.Length..],""):text;
        merchant=Contactless().Replace(merchant," ");merchant=NonToken().Replace(merchant," ").Trim();
        // Generic purchase labels are proposals only; do not make a blanket remembered key.
        if(Starts(merchant,"HOTEL")||Starts(merchant,"HOTELS")||Starts(merchant,"HOSTEL"))return new(null,null,"accommodation",true);
        if(Starts(merchant,"PASSE NAVEGANTE")||Starts(merchant,"PASSE MENSAL")||Starts(merchant,"BUS PASS")||Starts(merchant,"METRO PASS"))return new(null,null,"public-transport",true);
        foreach(var b in Brands)
            if(Starts(merchant,b.Alias))return b.Alias=="FARMACIA"?new(null,null,b.Category,true):new(Key("brand:"+b.Merchant),b.Merchant,b.Category,true);
        // Generic category words (farmácia) are proposals only, not blanket rules for all pharmacies.
        // Exact full normalized descriptions are learnable only if free of long numeric identifiers.
        if(merchant.Length is <3 or >80||!merchant.Any(char.IsLetter)||Sensitive().IsMatch(merchant)||description.Contains('@'))
            return new(null,null,null,true);
        return new(Key("exact:"+merchant),merchant,null,true);
    }
    internal static Dictionary<(string Key,string Kind),MerchantRule> Rules(SqliteConnection c,SqliteTransaction? tx)
    {
        using var cmd=LedgerStore.Command(c,tx,"SELECT merchant_key,kind,merchant_label,category_id FROM ledger_merchant_rules");
        using var r=cmd.ExecuteReader();var rules=new Dictionary<(string,string),MerchantRule>();
        while(r.Read()){var rule=new MerchantRule(r.GetString(0),r.GetString(1),r.GetString(2),r.GetString(3));rules.Add((rule.Key,rule.Kind),rule);}
        return rules;
    }
    internal static void Remember(SqliteConnection c,SqliteTransaction tx,MerchantIdentity identity,string kind,string category)
    {
        if(identity.Key is null||identity.Label is null)throw new FinLab.Core.InspectionException("This description cannot safely be remembered as a merchant rule. Save its category without remembering it.");
        using var cmd=LedgerStore.Command(c,tx,"""
            INSERT INTO ledger_merchant_rules(merchant_key,kind,merchant_label,category_id) VALUES($key,$kind,$label,$category)
            ON CONFLICT(merchant_key,kind) DO UPDATE SET merchant_label=excluded.merchant_label,category_id=excluded.category_id
            """,("$key",identity.Key),("$kind",kind),("$label",identity.Label),("$category",category));cmd.ExecuteNonQuery();
    }
    // Import applies only user-authorized learned rules; they remain derived metadata.
    internal static int ApplyLearned(SqliteConnection c,SqliteTransaction tx,string importId,IReadOnlyList<LedgerMovement> movements)
    {
        var rules=Rules(c,tx);if(rules.Count==0)return 0;
        using var cmd=LedgerStore.Command(c,tx,"""
            INSERT INTO ledger_category_assignments(import_id,sequence,category_id)
            SELECT $id,$seq,id FROM ledger_categories WHERE id=$category AND kind=$kind
            ON CONFLICT(import_id,sequence) DO NOTHING
            """,("$id",importId),("$seq",0),("$category",""),("$kind","debit"));
        int count=0;
        foreach(var m in movements)
        {
            var kind=m.AmountMinor<0?"debit":"credit";var identity=Identify(m.Description,kind);
            if(identity.Key is null||!rules.TryGetValue((identity.Key,kind),out var rule))continue;
            cmd.Parameters["$seq"].Value=m.Sequence;cmd.Parameters["$category"].Value=rule.CategoryId;cmd.Parameters["$kind"].Value=kind;
            count+=cmd.ExecuteNonQuery();
        }
        return count;
    }
}
