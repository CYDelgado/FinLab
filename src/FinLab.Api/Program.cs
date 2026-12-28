using FinLab.Api;
using FinLab.Core;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5074);
    options.Limits.MaxRequestBodySize = PdfInspector.MaxBytes;
    options.AddServerHeader = false;
});
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);

var dataDirectory = Environment.GetEnvironmentVariable("FINLAB_DATA_DIRECTORY")
    ?? Path.Combine(builder.Environment.ContentRootPath, "..", "..", "Data");
builder.Services.AddSingleton(new InspectionStore(Path.Combine(dataDirectory, "finlab.db")));
builder.Services.AddSingleton<PdfInspector>();
builder.Services.AddSingleton(new LedgerStore(Path.Combine(dataDirectory, "ledger.db")));
builder.Services.AddSingleton<ReviewSession>();
builder.Services.AddSingleton<TransferStore>();
builder.Services.AddSingleton<FinanceStore>();
builder.Services.AddSingleton<InvoiceStore>();
builder.Services.AddSingleton<LocalOllama>();
builder.Services.AddSingleton<ConfigurableStatementParser>();
builder.Services.AddSingleton<NovoBancoStatementParser>();
builder.Services.AddSingleton<ActivoBankStatementParser>();
var app = builder.Build();

// No remote binding, CORS or public API. Reject arbitrary Host headers (DNS rebinding)
// and cross-origin browser requests. Other local processes are not isolated.
app.Use(async (context, next) =>
{
    var req = context.Request;
    var host = req.Host.Host;
    if (host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
    {
        context.Response.StatusCode = 403;
        return;
    }
    if (req.Headers.TryGetValue("Origin", out var origin) &&
        !string.Equals(origin.ToString(), $"http://{req.Host}", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        return;
    }
    if (req.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "cross-site")
    {
        context.Response.StatusCode = 403;
        return;
    }
    context.Response.Headers["Cache-Control"] = "no-store";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", (LocalOllama ai) => Results.Ok(new { version = PdfInspector.Version, state = "ready", localOnly = true, aiEnabled = ai.Enabled }));
app.MapGet("/api/history", (InspectionStore store) => Results.Ok(store.History()));
app.MapDelete("/api/history/{hash}", (string hash, InspectionStore store) =>
{
    if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return Results.BadRequest(new { error = "Invalid inspection ID." });
    return store.Delete(hash) ? Results.NoContent() : Results.NotFound(new { error = "Inspection not found." });
});

var gate = new SemaphoreSlim(1, 1);
app.MapPost("/api/inspect", async (HttpRequest request, PdfInspector inspector, InspectionStore store, ReviewSession session, CancellationToken ct) =>
{
    if (!string.Equals(request.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "Send a PDF with Content-Type application/pdf." });
    if (request.ContentLength is > PdfInspector.MaxBytes)
        return Results.Json(new { error = "Choose a PDF no larger than 25 MiB." }, statusCode: 413);
    if (!await gate.WaitAsync(0, ct))
        return Results.Json(new { error = "Another inspection is running. Please try again shortly." }, statusCode: 429);
    try
    {
        session.Clear();
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        if (buffer.Length > PdfInspector.MaxBytes)
            return Results.Json(new { error = "Choose a PDF no larger than 25 MiB." }, statusCode: 413);
        var mode = request.Query["mode"].ToString() switch
        {
            "" or "auto" => ExtractionMode.Auto,
            "native" => ExtractionMode.Native,
            "poppler" => ExtractionMode.Poppler,
            "ocr" => ExtractionMode.Ocr,
            _ => throw new InspectionException("Unknown extraction mode.")
        };
        var report = inspector.Inspect(buffer.ToArray(), ct, mode);
        var duplicate = store.Record(report);
        session.Remember(report);
        return Results.Ok(new InspectionResponse(report, duplicate));
    }
    catch (InspectionException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (BadHttpRequestException ex) when (ex.StatusCode == 413)
    { return Results.Json(new { error = "Choose a PDF no larger than 25 MiB." }, statusCode: 413); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Results.StatusCode(499); }
    catch (Microsoft.Data.Sqlite.SqliteException)
    { return Results.Json(new { error = "Could not save local inspection metadata. Check the Data folder and retry." }, statusCode: 500); }
    catch (Exception)
    {
        // Do not echo parser exceptions; PDFs can contain sensitive text.
        return Results.BadRequest(new { error = "The PDF could not be read. It may be damaged, encrypted or unsupported. Try a locally unlocked copy." });
    }
    finally { gate.Release(); }
});

app.MapPost("/api/statement-preview", async (HttpRequest request, ConfigurableStatementParser parser, CancellationToken ct) =>
{
    if (!request.HasJsonContentType()) return Results.BadRequest(new { error = "Expected JSON preview request." });
    if (!await gate.WaitAsync(0, ct)) return Results.Json(new { error = "Another inspection is running. Please retry." }, statusCode: 429);
    try
    {
        var input = await request.ReadFromJsonAsync<StatementPreviewRequest>(cancellationToken: ct);
        if (input is null) return Results.BadRequest(new { error = "Missing preview request." });
        return Results.Ok(parser.Parse(input, ct));
    }
    catch (InspectionException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (BadHttpRequestException ex) when (ex.StatusCode == 413) { return Results.Json(new { error = "Preview request exceeds the size limit." }, statusCode: 413); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Results.StatusCode(499); }
    catch (Exception) { return Results.BadRequest(new { error = "Could not preview this layout. Check the mapped columns and formats." }); }
    finally { gate.Release(); }
});

app.MapPost("/api/mapped-review",async (HttpRequest request,ConfigurableStatementParser parser,ReviewSession session,CancellationToken ct) =>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a mapped review request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        session.InvalidatePreview();
        var input=await request.ReadFromJsonAsync<MappedReviewRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Missing mapped statement request."});
        var source=session.Source(input.SourceHash);
        var doc=MappedStatementReview.Build(input,source,parser,ct);
        return Results.Ok(doc with{ReviewToken=session.Publish(input.SourceHash,doc)});
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="Could not create a reviewed mapped statement. Check the input."});}
    finally{gate.Release();}
});

app.MapPost("/api/activobank-preview",async (HttpRequest request,ActivoBankStatementParser parser,ReviewSession session,CancellationToken ct) =>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a reviewed ActivoBank request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        session.InvalidatePreview();
        var input=await request.ReadFromJsonAsync<ActivoBankRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Missing statement request."});
        var doc=parser.ParseDocument(session.Source(input.SourceHash),ct,input.ExcludedLines);
        return Results.Ok(doc with{ReviewToken=session.Publish(input.SourceHash,doc)});
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="Could not preview the ActivoBank format. Check extracted text and use an alternative local extractor if needed."});}
    finally{gate.Release();}
});

app.MapPost("/api/novo-banco-preview", async (HttpRequest request, NovoBancoStatementParser parser, ReviewSession session, CancellationToken ct) =>
{
    if (!request.HasJsonContentType()) return Results.BadRequest(new { error = "Expected JSON preview request." });
    if (!await gate.WaitAsync(0, ct)) return Results.Json(new { error = "Another inspection is running. Please retry." }, statusCode: 429);
    try
    {
        session.InvalidatePreview();
        var input = await request.ReadFromJsonAsync<NovoBancoRequest>(cancellationToken: ct);
        if (input is null) return Results.BadRequest(new { error = "Missing preview request." });
        // Browser previews intended for import are always re-derived from the
        // server's current inspection, not caller-supplied extracted words.
        if(!string.IsNullOrEmpty(input.SourceHash))
        {
            var source=session.Source(input.SourceHash);
            var result=parser.ParseDocument(input with{Pages=source},ct);
            return Results.Ok(result with{ReviewToken=session.Publish(input.SourceHash,result)});
        }
        return Results.Ok(parser.ParseDocument(input, ct));
    }
    catch (InspectionException ex) { return Results.BadRequest(new { error = ex.Message }); }
    catch (BadHttpRequestException ex) when (ex.StatusCode == 413) { return Results.Json(new { error = "Preview request exceeds the size limit." }, statusCode: 413); }
    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Results.StatusCode(499); }
    catch (Exception) { return Results.BadRequest(new { error = "Could not preview this Novo Banco format. Check the PDF text and statement year." }); }
    finally { gate.Release(); }
});

app.MapDelete("/api/review", async (ReviewSession session, CancellationToken ct) =>
{
    await gate.WaitAsync(ct);
    try {session.Clear();return Results.NoContent();}
    finally {gate.Release();}
});
app.MapGet("/api/ledger/accounts", (LedgerStore ledger) => Results.Ok(ledger.Accounts()));
app.MapGet("/api/ledger/accounts/{id}", (string id,int? offset,LedgerStore ledger) =>
{
    try
    {
        var detail=ledger.Detail(id,offset??0);
        return detail is null?Results.NotFound(new{error="Ledger account not found."}):Results.Ok(detail);
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
});
app.MapPost("/api/ledger/import", async (HttpRequest request,ReviewSession session,LedgerStore ledger,CancellationToken ct) =>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a reviewed JSON import request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<LedgerImportRequest>(cancellationToken:ct);
        if(input is null||!input.Confirmed)return Results.BadRequest(new{error="Confirm visual review and local ledger storage before importing."});
        var (hash,account)=session.Get(input.ReviewToken,input.AccountIndex);
        ct.ThrowIfCancellationRequested();
        return Results.Ok(ledger.Import(hash,account,input.AccountName));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Microsoft.Data.Sqlite.SqliteException){return Results.Json(new{error="The ledger import was not completed. Check the local database and retry."},statusCode:409);}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="Could not import the reviewed account. No partial import is stored."});}
    finally{gate.Release();}
});
app.MapDelete("/api/ledger/imports/{id}",async (string id,LedgerStore ledger,CancellationToken ct) =>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try {return ledger.DeleteImport(id)?Results.NoContent():Results.NotFound(new{error="Import not found."});}
    catch(Microsoft.Data.Sqlite.SqliteException){return Results.Json(new{error="Could not remove the statement import."},statusCode:409);}
    finally{gate.Release();}
});

app.MapGet("/api/transfers", (int? windowDays,int? suggestionOffset,int? confirmedOffset,TransferStore transfers) =>
{
    try{return Results.Ok(transfers.Overview(windowDays??TransferStore.DefaultWindow,suggestionOffset??0,confirmedOffset??0));}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
});
app.MapPost("/api/transfers/confirm",async (HttpRequest request,TransferStore transfers,CancellationToken ct) =>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a transfer confirmation request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<ConfirmTransferRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Choose two stored movements to confirm."});
        ct.ThrowIfCancellationRequested();return Results.Ok(transfers.Confirm(input));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Microsoft.Data.Sqlite.SqliteException){return Results.Json(new{error="Transfer was not linked. Refresh the ledger and retry."},statusCode:409);}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="Could not confirm the transfer."});}
    finally{gate.Release();}
});
app.MapDelete("/api/transfers/{id}",async (string id,TransferStore transfers,CancellationToken ct) =>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try{return transfers.Undo(id)?Results.NoContent():Results.NotFound(new{error="Transfer link not found."});}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Microsoft.Data.Sqlite.SqliteException){return Results.Json(new{error="Could not undo the transfer link."},statusCode:409);}
    finally{gate.Release();}
});

// Derived finance endpoints: mutation gate serialises review, links and classifications.
app.MapGet("/api/finance/months",(FinanceStore finance)=>Results.Ok(finance.Months()));
app.MapGet("/api/finance/categories",(FinanceStore finance)=>Results.Ok(finance.Categories()));
app.MapGet("/api/finance/category-groups",()=>Results.Ok(CategoryCatalog.Groups));
app.MapPost("/api/finance/categories",async (HttpRequest request,FinanceStore finance,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a new category request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<CreateCategoryRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Enter a category name and group."});
        return Results.Ok(finance.CreateCategory(input));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="The category could not be created."});}
    finally{gate.Release();}
});
app.MapPut("/api/finance/categories/{id}",async (string id,HttpRequest request,FinanceStore finance,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a category name."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<RenameCategoryRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Enter a category name."});
        return Results.Ok(finance.RenameCategory(id,input));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="The category could not be renamed."});}
    finally{gate.Release();}
});
app.MapDelete("/api/finance/categories/{id}",async (string id,FinanceStore finance,CancellationToken ct)=>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try{finance.RemoveCategory(id);return Results.NoContent();}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="The category could not be removed."});}
    finally{gate.Release();}
});
app.MapGet("/api/finance/month",(string month,int? offset,bool? unassigned,FinanceStore finance)=>
{
    try{return Results.Ok(finance.Overview(month,offset??0,unassigned??false));}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
});
app.MapPost("/api/finance/category",async (HttpRequest request,FinanceStore finance,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a category request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<CategorizeRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Choose a movement and category."});
        finance.Categorize(input);return Results.NoContent();
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="Category could not be saved."});}
    finally{gate.Release();}
});
app.MapGet("/api/finance/merchant-rules",(FinanceStore finance)=>Results.Ok(finance.MerchantRules()));
app.MapDelete("/api/finance/merchant-rules/{kind}/{key}",async (string kind,string key,FinanceStore finance,CancellationToken ct)=>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try{return finance.ForgetMerchant(key,kind)?Results.NoContent():Results.NotFound(new{error="Merchant rule not found."});}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="Merchant rule could not be removed."});}
    finally{gate.Release();}
});
app.MapPost("/api/finance/categories/bulk",async (HttpRequest request,FinanceStore finance,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a bulk category request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<BulkCategoryRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Select categories to approve."});
        ct.ThrowIfCancellationRequested();return Results.Ok(finance.CategorizeBatch(input));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="The category batch was not saved. Refresh and retry."});}
    finally{gate.Release();}
});
app.MapGet("/api/finance/ai",(LocalOllama ai)=>Results.Ok(new{enabled=ai.Enabled,model=ai.Model}));
app.MapPost("/api/finance/ai",async (HttpRequest request,FinanceStore finance,LocalOllama ai,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a local AI request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<AiCategoryRequest>(cancellationToken:ct);
        if(input is null||!input.Confirmed)return Results.BadRequest(new{error="Confirm local model use first."});
        var movement=finance.SuggestInput(input.Movement);
        return Results.Ok(await ai.Suggest(movement,finance.Categories(),ct));
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(OperationCanceledException) when(ct.IsCancellationRequested){return Results.StatusCode(499);}
    catch(Exception){return Results.BadRequest(new{error="The local model is unavailable, timed out, or returned invalid JSON. Manual categorisation is still available."});}
    finally{gate.Release();}
});

app.MapGet("/api/invoices",(int? offset,InvoiceStore invoices)=>
{
    try{return Results.Ok(invoices.List(offset??0));}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
});
app.MapGet("/api/invoices/{id}/candidates",(string id,InvoiceStore invoices)=>
{
    try{return Results.Ok(invoices.Candidates(id));}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
});
app.MapGet("/api/invoice-draft",async (string hash,ReviewSession session,CancellationToken ct)=>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try{return Results.Ok(InvoiceStore.Draft(session.InvoiceSource(hash)));}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    finally{gate.Release();}
});
app.MapPost("/api/invoices",async (HttpRequest request,ReviewSession session,InvoiceStore invoices,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected verified invoice details."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<InvoiceCreateRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Enter invoice details."});
        _=session.InvoiceSource(input.SourceHash);
        return Results.Ok(new{id=invoices.Save(input)});
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="The invoice could not be saved. Check the entries."});}
    finally{gate.Release();}
});
app.MapPost("/api/invoices/link",async (HttpRequest request,InvoiceStore invoices,CancellationToken ct)=>
{
    if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected invoice link request."});
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try
    {
        var input=await request.ReadFromJsonAsync<InvoiceLinkRequest>(cancellationToken:ct);
        if(input is null)return Results.BadRequest(new{error="Select an invoice and payment."});
        invoices.Link(input);return Results.NoContent();
    }
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="The link was refused. Check amount, date window, existing links and transfer status."});}
    finally{gate.Release();}
});
app.MapDelete("/api/invoices/{id}",async (string id,bool? onlyLink,InvoiceStore invoices,CancellationToken ct)=>
{
    if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
    try{return invoices.Remove(id,onlyLink??false)?Results.NoContent():Results.NotFound(new{error="Invoice or link not found."});}
    catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
    catch(Exception){return Results.BadRequest(new{error="Invoice change was not completed."});}
    finally{gate.Release();}
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine("FinLab v0.2.6 is ready at http://localhost:5074 (Ctrl+C to stop)."));
app.Run();
