require('dotenv').config();
const fs = require('fs');
const path = require('path');
const {
  Client,
  GatewayIntentBits,
  REST,
  Routes,
  SlashCommandBuilder,
  ActionRowBuilder,
  ButtonBuilder,
  ButtonStyle,
  ModalBuilder,
  TextInputBuilder,
  TextInputStyle
} = require('discord.js');

const TOKEN = process.env.DISCORD_BOT_TOKEN;
const WEBSITE = (process.env.WEBSITE_URL || '').replace(/\/$/, '');
const SECRET = process.env.DISCORD_BOT_API_SECRET;
const CONFIG_FILE = path.join(__dirname, 'data', 'config.json');

function loadConfig() {
  try { return JSON.parse(fs.readFileSync(CONFIG_FILE, 'utf8')); } catch { return {}; }
}
function saveConfig(c) {
  fs.mkdirSync(path.dirname(CONFIG_FILE), { recursive: true });
  fs.writeFileSync(CONFIG_FILE, JSON.stringify(c, null, 2));
}

async function api(method, pathname, body) {
  const res = await fetch(WEBSITE + pathname, {
    method,
    headers: {
      'Content-Type': 'application/json',
      'Authorization': 'Bearer ' + SECRET
    },
    body: body ? JSON.stringify(body) : undefined
  });
  const text = await res.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch {}
  if (!res.ok) throw new Error((json && (json.message || json.error)) || text || ('HTTP ' + res.status));
  return json;
}

async function findAccountByDiscord(discordId) {
  let after = 0;
  while (true) {
    const page = await api('GET', '/v1/discord/bot/accounts?after=' + after);
    const rows = Array.isArray(page) ? page : (page.data || page.accounts || []);
    if (!rows.length) return null;
    const match = rows.find(r => String(r.DiscordId) === String(discordId));
    if (match) return match;
    after = rows[rows.length - 1].UserId;
    if (rows.length < 500) return null;
  }
}

const client = new Client({ intents: [GatewayIntentBits.Guilds] });

const commands = [
  new SlashCommandBuilder().setName('reset-password').setDescription('Reset your website password in DMs.'),
  new SlashCommandBuilder().setName('setup').setDescription('Admin: set the channel for approval requests.')
    .addChannelOption(o => o.setName('channel').setDescription('Channel for requests').setRequired(true))
].map(c => c.toJSON());

client.once('ready', async () => {
  console.log('Bot ready as', client.user.tag);
  const rest = new REST({ version: '10' }).setToken(TOKEN);
  try {
    await rest.put(Routes.applicationCommands(client.user.id), { body: commands });
    console.log('Slash commands registered.');
  } catch (e) { console.error('Command registration failed:', e); }
});

client.on('interactionCreate', async (interaction) => {
  try {
    if (interaction.isChatInputCommand()) {
      if (interaction.commandName === 'reset-password') {
        await interaction.deferReply({ ephemeral: true });
        const account = await findAccountByDiscord(interaction.user.id);
        if (!account) {
          await interaction.editReply('Please make an account on the website first, then you can use this.');
          return;
        }
        let info = null;
        try { info = await api('GET', '/v1/discord/bot/lookup?userId=' + account.UserId); } catch {}
        const name = (info && (info.displayName || info.username)) || ('user ' + account.UserId);
        const row = new ActionRowBuilder().addComponents(
          new ButtonBuilder().setCustomId('rp_yes_' + interaction.user.id).setLabel('Yes').setStyle(ButtonStyle.Success),
          new ButtonBuilder().setCustomId('rp_no_' + interaction.user.id).setLabel('No').setStyle(ButtonStyle.Danger)
        );
        await interaction.editReply({ content: 'Are you ' + name + '?', components: [row] });
        return;
      }
      if (interaction.commandName === 'setup') {
        if (!interaction.memberPermissions || !interaction.memberPermissions.has('Administrator')) {
          await interaction.reply({ content: 'Only admins can use this.', ephemeral: true });
          return;
        }
        const ch = interaction.options.getChannel('channel');
        const cfg = loadConfig();
        cfg.requestChannelId = ch.id;
        saveConfig(cfg);
        process.env.REQUEST_CHANNEL_ID = ch.id;
        await interaction.reply({ content: 'Approval requests will go to ' + ch.toString() + '.', ephemeral: true });
        return;
      }
    }

    if (interaction.isModalSubmit() && interaction.customId.startsWith('rp_modal_')) {
      const password = interaction.fields.getTextInputValue('password');
      await interaction.deferReply({ ephemeral: true });
      try {
        await api('POST', '/v1/discord/bot/reset-password', { DiscordId: interaction.user.id, NewPassword: password });
        await interaction.editReply('Your password was updated on the website.');
      } catch (e) {
        await interaction.editReply('Reset failed: ' + e.message);
      }
      return;
    }

    if (interaction.isButton()) {
      if (interaction.customId.startsWith('rp_yes_')) {
        const modal = new ModalBuilder()
          .setCustomId('rp_modal_' + interaction.user.id)
          .setTitle('Reset website password');
        const input = new TextInputBuilder()
          .setCustomId('password')
          .setLabel('New password')
          .setStyle(TextInputStyle.Short)
          .setMinLength(6)
          .setMaxLength(128)
          .setRequired(true);
        modal.addComponents(new ActionRowBuilder().addComponents(input));
        await interaction.showModal(modal);
        return;
      }
      if (interaction.customId.startsWith('rp_no_')) {
        await interaction.update({ content: 'Please link the correct account on the website, then try again.', components: [] });
        return;
      }
    }
  } catch (e) {
    console.error(e);
    if (interaction.isRepliable()) {
      try { await interaction.reply({ content: 'Error: ' + e.message, ephemeral: true }); } catch {}
    }
  }
});

client.login(TOKEN).catch(e => { console.error('Login failed:', e); process.exit(1); });
