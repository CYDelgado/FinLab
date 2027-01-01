using FinLab.Core;

namespace FinLab.Api;

internal static class InspectionEndpoints
{
    internal static void Map(WebApplication app, SemaphoreSlim gate)
    {
        app.MapGet("/api/health", (LocalOllama ai) => Results.Ok(new { version = PdfInspector.Version, state = "ready", localOnly = true, aiEnabled = ai.Enabled }));
        app.MapGet("/api/history", (InspectionStore store) => Results.Ok(store.History()));
        app.MapDelete("/api/history/{hash}", (string hash, InspectionStore store) =>
        {
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) return Results.BadRequest(new { error = "Invalid inspection ID." });
            return store.Delete(hash) ? Results.NoContent() : Results.NotFound(new { error = "Inspection not found." });
        });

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

        app.MapPost("/api/review/correct",async (HttpRequest request,ReviewSession session,CancellationToken ct)=>
        {
            if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected a verified correction request."});
            if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
            try{var input=await request.ReadFromJsonAsync<CorrectMovementRequest>(cancellationToken:ct);if(input is null)return Results.BadRequest(new{error="Choose a source row to correct."});return Results.Ok(session.Correct(input));}
            catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}catch(Exception){return Results.BadRequest(new{error="Correction was not applied."});}finally{gate.Release();}
        });
        app.MapDelete("/api/review", async (ReviewSession session, CancellationToken ct) =>
        {
            await gate.WaitAsync(ct);
            try {session.Clear();return Results.NoContent();}
            finally {gate.Release();}
        });
    }
}
