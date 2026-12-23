// The invented web shop of the README pictures: its source files, tasks, links and facts.

const lib = (refs) => `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
  <ItemGroup>
${refs.map((r) => `    <ProjectReference Include="../DemoShop.${r}/DemoShop.${r}.csproj" />`).join("\n")}
  </ItemGroup>
</Project>
`;
const program = (sdk, refs) => lib(refs).replace("Microsoft.NET.Sdk", sdk).replace("<TargetFramework>", "<OutputType>Exe</OutputType><TargetFramework>");

/** One class per file: the constructor parameters are what the Atlas draws as links between components. */
const cls = (module, name, deps, body, folder = `Api/${module}`) => [
  `src/DemoShop.${folder}/${name}.cs`,
  `namespace DemoShop.${module};

public sealed class ${name}(${deps.map((d) => `${d} ${d[0].toLowerCase()}${d.slice(1)}`).join(", ")})
{
    ${body}
}
`,
];

const components = [
  cls("Orders", "CartService", ["ProductCatalog"], "public decimal Total(long cartId) => 0m;"),
  cls("Orders", "CheckoutService", ["CartService", "OrderStore", "PaymentService"], "public long PlaceOrder(long cartId) => cartId;"),
  cls("Orders", "OrderStore", ["ShopDbContext"], "public int Count() => shopDbContext.Orders.Count();"),
  cls("Worker", "OrderExport", ["ShopDbContext"], "public string ToCsv() => string.Empty;", "Worker"),
  cls("Orders", "ProductCatalog", ["ShopDbContext"], "public int Count() => shopDbContext.Products.Count();"),
  cls("Payments", "PaymentService", ["PaymentGateway", "PaymentStore"], "public void Pay(long orderId, decimal amount) { }"),
  cls("Payments", "RefundService", ["PaymentGateway", "PaymentStore"], "public void Refund(long orderId) { }"),
  cls("Payments", "PaymentWebhook", ["PaymentStore"], "public void Receive(string body) { }"),
  cls("Payments", "PaymentGateway", [], "public void Send(string request) { }"),
  cls("Payments", "PaymentStore", ["ShopDbContext"], "public int Count() => shopDbContext.Payments.Count();"),
  cls("Shipping", "DeliveryDates", ["CarrierClient"], "public DateOnly Promise(long orderId) => default;"),
  cls("Worker", "ShippingLabels", ["ShopDbContext"], "public byte[] Print(long orderId) => [];", "Worker"),
  cls("Shipping", "CarrierClient", [], "public void Book(long orderId) { }"),
];
const register = (names) => names.map((n) => `builder.Services.AddScoped<${n}>();`).join("\n");

const entities = {
  Order: 'public long Id { get; set; }\n    public string Number { get; set; } = "";\n    public decimal Total { get; set; }',
  Payment: "public long Id { get; set; }\n    public long OrderId { get; set; }\n    public decimal Amount { get; set; }",
  Product: 'public long Id { get; set; }\n    public string Name { get; set; } = "";',
};

/** Path under the project folder to content. */
export const files = Object.fromEntries([
  ["README.md", "# Demo shop\n\nAn invented web shop.\n"],
  ["docs/refunds.md", "# Refunds\n\nA refund goes back to the card that paid.\n"],
  ["src/DemoShop.Api/DemoShop.Api.csproj", program("Microsoft.NET.Sdk.Web", ["Data"])],
  [
    "src/DemoShop.Api/Program.cs",
    `var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k => k.ListenLocalhost(5080));
builder.Services.AddDbContext<ShopDbContext>();
${register(["CartService", "CheckoutService", "OrderStore", "ProductCatalog", "PaymentService", "RefundService", "PaymentWebhook", "PaymentGateway", "PaymentStore", "DeliveryDates", "CarrierClient"])}
builder.Build().Run();
`,
  ],
  ["src/DemoShop.Worker/DemoShop.Worker.csproj", program("Microsoft.NET.Sdk.Worker", ["Data"])],
  ["src/DemoShop.Worker/Program.cs", `var builder = Host.CreateApplicationBuilder(args);\n${register(["OrderExport", "ShippingLabels"])}\nbuilder.Build().Run();\n`],
  ["src/DemoShop.Data/DemoShop.Data.csproj", lib([])],
  [
    "src/DemoShop.Data/ShopDbContext.cs",
    `namespace DemoShop.Data;

public sealed class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
${Object.keys(entities)
  .map((e) => `    public DbSet<${e}> ${e}s => Set<${e}>();`)
  .join("\n")}

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
${Object.keys(entities)
  .map((e) => `        modelBuilder.Entity<${e}>().ToTable("${e}s");`)
  .join("\n")}
    }
}
`,
  ],
  ...Object.entries(entities).map(([name, body]) => [`src/DemoShop.Data/${name}.cs`, `namespace DemoShop.Data;\n\npublic sealed class ${name}\n{\n    ${body}\n}\n`]),
  ...components,
]);

/** What `aghub atlas push` reads. */
export const landscape = { project: { root: ".", roles: false, probe: false } };

const criterion = (when, shall) => `AC1: WHEN ${when} SHALL ${shall} check: the checkout tests pass`;

/** In the order of their numbers, DEMO-1 first. `by` is the agent session that adds the task; none = the owner. */
export const tasks = [
  { title: "Checkout rejects a postcode with a space", p: "P1", size: "XS", label: "bug", by: 0, body: "Customers type 'SW1A 1AA' and cannot pay.", acceptance: criterion("a postcode holds a space", "the checkout accept it") },
  { title: "Send one order confirmation, not two", p: "P2", size: "S", label: "email", by: 0, body: "The worker and the API both send the mail." },
  {
    title: "Payment webhook runs twice after a timeout",
    p: "P1",
    size: "M",
    label: "payments",
    by: 0,
    body: "The provider repeats the call when the first answer takes over 10 seconds.",
    acceptance: criterion("the provider repeats a webhook", "the payment be stored once"),
  },
  { title: "Load the cart page in under one second", p: "P2", size: "L", label: "speed", by: 1, body: "Three queries per line of the cart; one is enough." },
  { title: "Export the order list as CSV", p: "P2", size: "M", label: "export", body: "Accounting wants one row per order with two decimals." },
  { title: "Coupon codes ignore upper and lower case", p: "P3", size: "S", label: "checkout", body: "'SUMMER' and 'summer' are the same coupon." },
  { title: "Show the delivery date on the order page", p: "P2", size: "M", label: "shipping", body: "The carrier already sends the date; the page does not show it." },
  { title: "Call the basket a cart in every email", p: "P3", size: "XS", label: "email", body: "The site says cart, the mails say basket." },
  { title: "Let support refund a single payment", p: "P2", size: "M", label: "payments", body: "Support can only refund a whole order today." },
  { title: "Stream large exports to the browser", p: "P2", size: "L", label: "export", by: 1, body: "An export of 50,000 orders fills the memory of the API." },
  { title: "Choose a carrier for parcels over 20 kg", p: "P2", size: "S", label: "needs-owner", by: 1, body: "Two carriers take heavy parcels. The first is cheaper, the second is two days faster." },
  {
    title: "Refund fails for orders paid in two parts",
    p: "P1",
    size: "S",
    label: "bug",
    by: 0,
    body: "A customer pays 40 by gift card and 60 by card. The refund sends back 60 and stops.\n\nThe sum is built in src/DemoShop.Api/Payments/RefundService.cs.",
    acceptance: criterion("an order has two payments", "the refund cover both"),
  },
  { title: "Product search ignores accents", p: "P2", size: "S", label: "search", body: "A search for 'creme' does not find 'crème'." },
  { title: "Mail the customer when a refund is paid", p: "P3", size: "S", label: "email", body: "Support answers this question by hand every day." },
  { title: "Dark theme for the shop admin", p: "P4", size: "M", label: "admin", body: "Asked for by the evening shift." },
];

export const links = [
  ["DEMO-10", "blocks", "DEMO-5"],
  ["DEMO-12", "blocks", "DEMO-9"],
  ["DEMO-12", "blocks", "DEMO-14"],
  ["DEMO-12", "discovered-from", "DEMO-3"],
];

export const notes = [
  { id: "DEMO-12", by: 0, text: "Reproduced with a gift card and a card. RefundService reads the first payment only." },
  { id: "DEMO-3", by: 0, text: "The provider sends the same event id both times: store it and skip the second call." },
];

export const claims = [
  { id: "DEMO-3", by: 0 },
  { id: "DEMO-4", by: 1 },
];

export const closed = [
  { id: "DEMO-1", by: 0, outcome: "The postcode is trimmed and spaces are allowed" },
  { id: "DEMO-2", by: 0, outcome: "Only the worker sends the confirmation" },
];

/** `about`: the graph nodes the fact is linked to. */
export const facts = [
  { type: "project", text: "A refund goes to the card that paid, never to a gift card.", why: "The payment provider refuses anything else.", about: ["task:DEMO-12"] },
  { type: "project", text: "An order can have several payments: sum them all.", why: "Gift cards pay a part of an order.", about: ["task:DEMO-12"] },
  { type: "reference", text: "The provider repeats a webhook not answered in 10 seconds.", about: ["task:DEMO-3"] },
  { type: "project", text: "Prices are stored in cents, without VAT.", about: [] },
  { type: "feedback", text: "Write mails to customers in plain words, no order codes.", about: ["task:DEMO-14"] },
  { type: "project", text: "The nightly export must end before the shop opens at 08:00.", about: ["task:DEMO-10"] },
];
