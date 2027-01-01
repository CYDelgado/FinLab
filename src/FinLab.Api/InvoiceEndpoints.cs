using FinLab.Core;

namespace FinLab.Api;

internal static class InvoiceEndpoints
{
    internal static void Map(WebApplication app, SemaphoreSlim gate)
    {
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
        app.MapGet("/api/invoices/{id}/allocations",(string id,int? offset,InvoiceStore invoices)=>
        {
            try{return Results.Ok(invoices.PartialCandidates(id,offset??0));}catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}
        });
        app.MapPost("/api/invoices/allocate",async (HttpRequest request,InvoiceStore invoices,CancellationToken ct)=>
        {
            if(!request.HasJsonContentType())return Results.BadRequest(new{error="Expected invoice allocation request."});
            if(!await gate.WaitAsync(0,ct))return Results.Json(new{error="Another operation is running. Please retry."},statusCode:429);
            try{var input=await request.ReadFromJsonAsync<AllocationRequest>(cancellationToken:ct);if(input is null)return Results.BadRequest(new{error="Select an invoice and payment amount."});invoices.Allocate(input);return Results.NoContent();}
            catch(InspectionException ex){return Results.BadRequest(new{error=ex.Message});}catch(Exception){return Results.BadRequest(new{error="Allocation was not saved."});}finally{gate.Release();}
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

    }
}
