using FinLab.Core;

namespace FinLab.Api;

internal static class LedgerEndpoints
{
    internal static void Map(WebApplication app, SemaphoreSlim gate)
    {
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

    }
}
