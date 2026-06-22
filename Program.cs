using Telegram.Bot;
// BOT_TOKEN from appsettings.jon
var bot = new TelegramBotClient("BOT_TOKEN");
var me = await bot.GetMe();
Console.WriteLine($"Hello, World! I am Telegram Handler Bot.");