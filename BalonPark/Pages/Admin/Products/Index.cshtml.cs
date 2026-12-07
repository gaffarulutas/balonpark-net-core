using Microsoft.AspNetCore.Mvc;
using BalonPark.Data;
using BalonPark.Helpers;
using BalonPark.Models;
using BalonPark.Services;
using BalonPark.Services.CatalogSync;

namespace BalonPark.Pages.Admin.Products;

public class IndexModel(
    ProductRepository productRepository,
    ProductImageRepository productImageRepository,
    CategoryRepository categoryRepository,
    SubCategoryRepository subCategoryRepository,
    PdfService pdfService,
    ExcelService excelService,
    IUrlService urlService,
    ICacheService cacheService,
    ICatalogSyncPublisher catalogSync,
    IPriceSiteCatalog priceSiteCatalog)
    : BaseAdminPage
{
    public List<Product> Products { get; set; } = [];
    public Dictionary<int, ProductImage?> MainImages { get; set; } = new();
    public new List<Category> Categories { get; set; } = [];
    public List<SubCategory> SubCategories { get; set; } = [];
    
    [BindProperty(SupportsGet = true)]
    public List<int> SelectedCategoryIds { get; set; } = [];
    
    [BindProperty(SupportsGet = true)]
    public List<int> SelectedSubCategoryIds { get; set; } = [];
    
    [BindProperty(SupportsGet = true)]
    public string? ProductNameFilter { get; set; }
    
    [BindProperty(SupportsGet = true)]
    public string? ProductIdFilter { get; set; }
    
    [BindProperty(SupportsGet = true)]
    public string? StatusFilter { get; set; } // "all" | "active" | "inactive"
    
    [BindProperty(SupportsGet = true)]
    public string? SortBy { get; set; } // "displayOrder" | "name" | "nameDesc" | "price" | "priceDesc" | "stock" | "newest" | "oldest"
    
    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;
    
    public int PageSize { get; set; } = 20;
    public int TotalProducts { get; set; }
    public int TotalPages { get; set; }
    
    [TempData]
    public string? SuccessMessage { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public IReadOnlyList<PriceSiteStatus> PriceSites { get; private set; } = [];

    [BindProperty]
    public string? ReturnUrl { get; set; }

    /// <summary>
    /// Mevcut filtreleri koruyarak sayfa ve link için query string üretir.
    /// </summary>
    public string GetFilterQueryString(int? pageNumber = null)
    {
        var q = new List<string>();
        if (pageNumber.HasValue && pageNumber.Value > 1)
            q.Add($"PageNumber={pageNumber.Value}");
        foreach (var id in SelectedCategoryIds)
            q.Add($"SelectedCategoryIds={id}");
        foreach (var id in SelectedSubCategoryIds)
            q.Add($"SelectedSubCategoryIds={id}");
        if (!string.IsNullOrWhiteSpace(ProductNameFilter))
            q.Add($"ProductNameFilter={Uri.EscapeDataString(ProductNameFilter)}");
        if (!string.IsNullOrWhiteSpace(ProductIdFilter))
            q.Add($"ProductIdFilter={Uri.EscapeDataString(ProductIdFilter)}");
        if (!string.IsNullOrWhiteSpace(StatusFilter) && StatusFilter != "all")
            q.Add($"StatusFilter={Uri.EscapeDataString(StatusFilter)}");
        if (!string.IsNullOrWhiteSpace(SortBy))
            q.Add($"SortBy={Uri.EscapeDataString(SortBy)}");
        return q.Count > 0 ? "?" + string.Join("&", q) : "";
    }

    public async Task OnGetAsync()
    {
        // Kategorileri ve alt kategorileri yükle
        Categories = (await categoryRepository.GetAllAsync()).ToList();
        SubCategories = (await subCategoryRepository.GetAllAsync()).ToList();
        
        // UrlService'i ViewData'ya ekle
        ViewData["UrlService"] = urlService;
        
        // Filtreleme uygula
        var allProducts = (await productRepository.GetAllAsync()).ToList();
        
        // Kategori filtresi
        if (SelectedCategoryIds.Any())
        {
            allProducts = allProducts.Where(p => SelectedCategoryIds.Contains(p.CategoryId)).ToList();
        }
        
        // Alt kategori filtresi
        if (SelectedSubCategoryIds.Any())
        {
            allProducts = allProducts.Where(p => SelectedSubCategoryIds.Contains(p.SubCategoryId)).ToList();
        }
        
        // Ürün adı filtresi
        if (!string.IsNullOrWhiteSpace(ProductNameFilter))
        {
            allProducts = allProducts.Where(p => 
                p.Name.Contains(ProductNameFilter, StringComparison.CurrentCultureIgnoreCase)).ToList();
        }
        
        // Ürün ID filtresi
        if (!string.IsNullOrWhiteSpace(ProductIdFilter))
        {
            if (int.TryParse(ProductIdFilter, out int productId))
            {
                allProducts = allProducts.Where(p => p.Id == productId).ToList();
            }
        }
        
        // Durum filtresi (Aktif / Pasif)
        if (!string.IsNullOrWhiteSpace(StatusFilter) && StatusFilter != "all")
        {
            bool isActive = StatusFilter.Equals("active", StringComparison.OrdinalIgnoreCase);
            allProducts = allProducts.Where(p => p.IsActive == isActive).ToList();
        }
        
        // Sıralama (varsayılan: sitede kullanılan DisplayOrder sırası)
        allProducts = SortBy switch
        {
            "name" => allProducts.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "nameDesc" => allProducts.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            "price" => allProducts.OrderBy(p => p.Price).ToList(),
            "priceDesc" => allProducts.OrderByDescending(p => p.Price).ToList(),
            "stock" => allProducts.OrderBy(p => p.Stock).ToList(),
            "oldest" => allProducts.OrderBy(p => p.CreatedAt).ToList(),
            "newest" => allProducts.OrderByDescending(p => p.CreatedAt).ToList(),
            "displayOrder" or _ => allProducts.OrderBy(p => p.DisplayOrder).ThenBy(p => p.Id).ToList()
        };
        
        // Pagination
        TotalProducts = allProducts.Count;
        TotalPages = (int)Math.Ceiling(TotalProducts / (double)PageSize);
        
        // Sayfa numarası kontrolü
        if (PageNumber < 1) PageNumber = 1;
        if (PageNumber > TotalPages && TotalPages > 0) PageNumber = TotalPages;
        
        // Sayfaya göre ürünleri al
        Products = allProducts
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToList();
        
        foreach (var product in Products)
        {
            var mainImage = await productImageRepository.GetMainImageAsync(product.Id);
            MainImages[product.Id] = mainImage;
        }

        PriceSites = await priceSiteCatalog.GetStatusesAsync();
    }

    public async Task<IActionResult> OnPostSavePriceFlagsAsync(List<string>? showPriceSites)
    {
        var known = await priceSiteCatalog.GetStatusesAsync();
        var enabled = new HashSet<string>(showPriceSites ?? [], StringComparer.OrdinalIgnoreCase);
        var map = known
            .Where(site => site.Reachable)
            .ToDictionary(site => site.Key, site => enabled.Contains(site.Key), StringComparer.OrdinalIgnoreCase);

        try
        {
            SuccessMessage = await priceSiteCatalog.SaveFlagsAsync(map);
        }
        catch (Exception)
        {
            ErrorMessage = "Fiyat görünürlüğü kaydedilemedi.";
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAdjustPricesAsync(List<string>? adjustSites, int percent, string? direction)
    {
        if (adjustSites == null || adjustSites.Count == 0)
        {
            ErrorMessage = "En az bir site seçin.";
            return RedirectToPage();
        }

        if (percent < PriceAdjustment.MinPercent || percent > PriceAdjustment.MaxPercent)
        {
            ErrorMessage = $"Yüzde {PriceAdjustment.MinPercent} ile {PriceAdjustment.MaxPercent} arasında olmalıdır.";
            return RedirectToPage();
        }

        var increase = string.Equals(direction, "increase", StringComparison.OrdinalIgnoreCase);
        if (!increase && !string.Equals(direction, "decrease", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "İşlem türü geçersiz.";
            return RedirectToPage();
        }

        try
        {
            SuccessMessage = await priceSiteCatalog.AdjustAsync(adjustSites, percent, increase);
        }
        catch (ArgumentOutOfRangeException)
        {
            ErrorMessage = $"Yüzde {PriceAdjustment.MinPercent} ile {PriceAdjustment.MaxPercent} arasında olmalıdır.";
        }
        catch (Exception)
        {
            ErrorMessage = "Fiyatlar güncellenemedi.";
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        try
        {
            var product = await productRepository.GetByIdAsync(id);
            await productRepository.DeleteAsync(id);
            
            // Cache'i temizle
            if (cacheService != null)
            {
                await cacheService.InvalidateProductsAsync();
                await cacheService.InvalidateProductAsync(id);
                if (product != null)
                {
                    await cacheService.InvalidateProductBySlugAsync(product.Slug);
                }
            }
            catalogSync.PublishDelete(CatalogSyncEntityType.Product, id);
            
            SuccessMessage = "Ürün başarıyla silindi!";
        }
        catch
        {
            SuccessMessage = "Ürün silinirken hata oluştu!";
        }

        if (AdminProductListUrl.IsSafe(ReturnUrl, Url.IsLocalUrl))
            return LocalRedirect(ReturnUrl!);

        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportPdfAsync(bool includePrices = true)
    {
        try
        {
            var allProducts = (await productRepository.GetAllAsync()).ToList();
            
            if (SelectedCategoryIds.Count != 0)
            {
                allProducts = allProducts.Where(p => SelectedCategoryIds.Contains(p.CategoryId)).ToList();
            }
            
            if (SelectedSubCategoryIds.Any())
            {
                allProducts = allProducts.Where(p => SelectedSubCategoryIds.Contains(p.SubCategoryId)).ToList();
            }
            
            if (!string.IsNullOrWhiteSpace(ProductNameFilter))
            {
                allProducts = allProducts.Where(p => 
                    p.Name.Contains(ProductNameFilter, StringComparison.CurrentCultureIgnoreCase)).ToList();
            }
            
            if (!string.IsNullOrWhiteSpace(ProductIdFilter))
            {
                if (int.TryParse(ProductIdFilter, out int productId))
                {
                    allProducts = allProducts.Where(p => p.Id == productId).ToList();
                }
            }
            
            if (!string.IsNullOrWhiteSpace(StatusFilter) && StatusFilter != "all")
            {
                bool isActive = StatusFilter.Equals("active", StringComparison.OrdinalIgnoreCase);
                allProducts = allProducts.Where(p => p.IsActive == isActive).ToList();
            }

            var productImages = new Dictionary<int, ProductImage?>();
            foreach (var product in allProducts)
            {
                try
                {
                    var mainImage = await productImageRepository.GetMainImageAsync(product.Id);
                    productImages[product.Id] = mainImage;
                }
                catch
                {
                    productImages[product.Id] = null;
                }
            }

            var htmlContent = GeneratePdfHtml(allProducts, productImages, includePrices);
            var fileName = includePrices
                ? $"Urun_Fiyat_Katalogu_{DateTime.Now:yyyyMMdd_HHmmss}.pdf"
                : $"Urun_Katalogu_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";
            var pdfBytes = await pdfService.GeneratePdfFromHtmlAsync(htmlContent, fileName, includePrices);

            return File(pdfBytes, "application/pdf", fileName);
        }
        catch (Exception ex)
        {
            
            // Return more detailed error information
            var errorMessage = $"PDF oluşturulurken hata oluştu: {ex.Message}";
            if (ex.InnerException != null)
            {
                errorMessage += $" İç Hata: {ex.InnerException.Message}";
            }
            
            return BadRequest(errorMessage);
        }
    }

    public async Task<IActionResult> OnGetExportExcelAsync()
    {
        try
        {
            var allProducts = (await productRepository.GetAllAsync()).ToList();
            
            if (SelectedCategoryIds.Any())
            {
                allProducts = allProducts.Where(p => SelectedCategoryIds.Contains(p.CategoryId)).ToList();
            }
            
            if (SelectedSubCategoryIds.Any())
            {
                allProducts = allProducts.Where(p => SelectedSubCategoryIds.Contains(p.SubCategoryId)).ToList();
            }
            
            if (!string.IsNullOrWhiteSpace(ProductNameFilter))
            {
                allProducts = allProducts.Where(p => 
                    p.Name.Contains(ProductNameFilter, StringComparison.CurrentCultureIgnoreCase)).ToList();
            }
            
            if (!string.IsNullOrWhiteSpace(ProductIdFilter))
            {
                if (int.TryParse(ProductIdFilter, out int productId))
                {
                    allProducts = allProducts.Where(p => p.Id == productId).ToList();
                }
            }
            
            if (!string.IsNullOrWhiteSpace(StatusFilter) && StatusFilter != "all")
            {
                bool isActive = StatusFilter.Equals("active", StringComparison.OrdinalIgnoreCase);
                allProducts = allProducts.Where(p => p.IsActive == isActive).ToList();
            }

            var productsWithImages = new List<ProductWithImage>();
            foreach (var product in allProducts)
            {
                try
                {
                    var mainImage = await productImageRepository.GetMainImageAsync(product.Id);
                    productsWithImages.Add(new ProductWithImage
                    {
                        Product = product,
                        MainImage = mainImage
                    });
                }
                catch
                {
                    productsWithImages.Add(new ProductWithImage
                    {
                        Product = product,
                        MainImage = null
                    });
                }
            }

            var fileName = $"Urun_Fiyat_Katalogu_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
            var excelBytes = excelService.GenerateExcelFromProducts(productsWithImages, fileName);

            return File(excelBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
        }
        catch (Exception ex)
        {
            
            // Return more detailed error information
            var errorMessage = $"Excel oluşturulurken hata oluştu: {ex.Message}";
            if (ex.InnerException != null)
            {
                errorMessage += $" İç Hata: {ex.InnerException.Message}";
            }
            
            return BadRequest(errorMessage);
        }
    }

    private string GeneratePdfHtml(List<Product> products, Dictionary<int, ProductImage?> productImages, bool includePrices)
    {
        var catalogTitle = includePrices ? "Ürün Fiyat Kataloğu" : "Ürün Kataloğu";
        var priceHeaders = includePrices
            ? @"
                        <th>Fiyat (₺)</th>
                        <th>Fiyat ($)</th>
                        <th>Fiyat (€)</th>"
            : "";
        var html = $@"
        <!DOCTYPE html>
        <html lang='tr'>
        <head>
            <meta charset='utf-8'>
            <meta name='viewport' content='width=device-width, initial-scale=1.0'>
            <title>{catalogTitle}</title>
            <style>
                {GetPdfStyles()}
            </style>
        </head>
        <body>
            <div class='header'>
                <h1>{catalogTitle}</h1>
                <p class='export-date'>Oluşturulma Tarihi: {DateTime.Now:dd.MM.yyyy HH:mm}</p>
                <p class='product-count'>Toplam {products.Count} ürün</p>
            </div>
            
            <table class='product-table'>
                <thead>
                    <tr>
                        <th>Resim</th>
                        <th>Ürün Kodu</th>
                        <th>Ürün Adı</th>{priceHeaders}
                    </tr>
                </thead>
                <tbody>";

        foreach (var product in products)
        {
            string imageSrc = "";
            if (productImages.ContainsKey(product.Id) && productImages[product.Id] != null)
            {
                try
                {
                    var imagePath = productImages[product.Id]!.LargePath;
                    var fullPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", imagePath.TrimStart('/'));
                    
                    if (System.IO.File.Exists(fullPath))
                    {
                        var imageBytes = System.IO.File.ReadAllBytes(fullPath);
                        imageSrc = $"data:image/jpeg;base64,{Convert.ToBase64String(imageBytes)}";
                    }
                }
                catch
                {
                    // Continue without image
                }
            }

            html += $@"
                    <tr data-product-id='{product.Id}' data-product-slug='{product.Slug}' data-category-slug='{product.CategorySlug}' data-subcategory-slug='{product.SubCategorySlug}'>
                        <td class='image-cell'>
                            {(string.IsNullOrEmpty(imageSrc) ? "<div class='no-image'>Resim Yok</div>" : $"<img src='{imageSrc}' class='product-image' alt='{product.Name?.Replace("'", "&#39;")}'>")}
                        </td>
                        <td class='code-cell'>U-{product.Id}</td>
                        <td class='name-cell'>{product.Name?.Replace("'", "&#39;")}</td>{(includePrices ? $@"
                        <td class='price-cell'>{product.Price:N2}</td>
                        <td class='price-cell'>{product.UsdPrice:N2}</td>
                        <td class='price-cell'>{product.EuroPrice:N2}</td>" : "")}
                    </tr>";
        }

        html += @"
                </tbody>
            </table>
        </body>
        </html>";

        return html;
    }

    private string GetPdfStyles()
    {
        return @"
            * {
                box-sizing: border-box;
            }
            body {
                font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif;
                font-size: 12px;
                line-height: 1.4;
                color: #333;
                margin: 0;
                padding: 20px;
                background: white;
            }
            .header {
                text-align: center;
                margin-bottom: 30px;
                border-bottom: 3px solid #6262a6;
                padding-bottom: 20px;
                page-break-inside: avoid;
            }
            .header h1 {
                color: #6262a6;
                font-size: 28px;
                margin: 0 0 15px 0;
                font-weight: 700;
            }
            .export-date, .product-count {
                margin: 8px 0;
                color: #666;
                font-size: 12px;
                font-weight: 500;
            }
            .product-table {
                width: 100%;
                border-collapse: collapse;
                margin-top: 20px;
                page-break-inside: auto;
            }
            .product-table th {
                background-color: #6262a6;
                color: white;
                padding: 15px 10px;
                text-align: left;
                font-weight: bold;
                border: 1px solid #ddd;
                font-size: 13px;
            }
            .product-table td {
                padding: 12px 10px;
                border: 1px solid #ddd;
                vertical-align: middle;
                font-size: 11px;
            }
            .product-table tr:nth-child(even) {
                background-color: #f8f9fa;
            }
            .product-table tr:hover {
                background-color: #e9ecef;
            }
            .image-cell {
                width: 90px;
                text-align: center;
            }
            .product-image {
                max-width: 70px;
                max-height: 70px;
                object-fit: cover;
                border: 2px solid #ddd;
                border-radius: 4px;
            }
            .no-image {
                width: 70px;
                height: 70px;
                background-color: #f0f0f0;
                border: 2px solid #ddd;
                display: flex;
                align-items: center;
                justify-content: center;
                font-size: 10px;
                color: #999;
                border-radius: 4px;
            }
            .code-cell {
                font-family: 'Courier New', monospace;
                font-weight: bold;
                color: #6262a6;
                text-align: center;
                min-width: 90px;
                font-size: 12px;
            }
            .name-cell {
                font-weight: bold;
                min-width: 220px;
                font-size: 12px;
            }
            .dimension-cell {
                min-width: 120px;
                font-size: 11px;
            }
            .price-cell {
                text-align: right;
                min-width: 90px;
                font-weight: bold;
                color: #6262a6;
                font-size: 12px;
            }
            @media print {
                body {
                    padding: 15px;
                }
                .product-table {
                    font-size: 10px;
                }
                .product-table th,
                .product-table td {
                    padding: 8px 6px;
                }
            }";
    }
}

