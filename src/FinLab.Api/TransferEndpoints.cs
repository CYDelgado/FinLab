using FinLab.Core;

namespace FinLab.Api;

internal static class TransferEndpoints
{
    internal static void Map(WebApplication app, SemaphoreSlim gate)
    {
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

    }
}
