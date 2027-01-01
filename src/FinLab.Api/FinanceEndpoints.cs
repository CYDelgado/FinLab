using FinLab.Core;

namespace FinLab.Api;

internal static class FinanceEndpoints
{
    internal static void Map(WebApplication app, SemaphoreSlim gate)
    {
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

    }
}
