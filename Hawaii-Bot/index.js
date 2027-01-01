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
  TextInputStyle,
  EmbedBuilder
} = require('discord.js');

const TOKEN = process.env.DISCORD_BOT_TOKEN;
let WEBSITE = (process.env.WEBSITE_URL || '').trim().replace(/\/$/, '');
if (WEBSITE && !/^https?:\/\//i.test(WEBSITE)) WEBSITE = 'https://' + WEBSITE;
const SECRET = process.env.DISCORD_BOT_API_SECRET;
const CONFIG_FILE = path.join(__dirname, 'data', 'config.json');
const POSTED_FILE = path.join(__dirname, 'data', 'posted.json');

function loadConfig() {
  try { return JSON.parse(fs.readFileSync(CONFIG_FILE, 'utf8')); } catch { return {}; }
}
function saveConfig(c) {
  fs.mkdirSync(path.dirname(CONFIG_FILE), { recursive: true });
  fs.writeFileSync(CONFIG_FILE, JSON.stringify(c, null, 2));
}
function loadPosted() {
  try { return new Set(JSON.parse(fs.readFileSync(POSTED_FILE, 'utf8'))); } catch { return new Set(); }
}
function savePosted(set) {
  fs.mkdirSync(path.dirname(POSTED_FILE), { recursive: true });
  fs.writeFileSync(POSTED_FILE, JSON.stringify([...set]));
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
const posted = loadPosted();

const commands = [
  new SlashCommandBuilder().setName('reset-password').setDescription('Reset your website password in DMs.'),
  new SlashCommandBuilder().setName('setup').setDescription('Admin: set the channel for approval requests.')
    .addChannelOption(o => o.setName('channel').setDescription('Channel for requests').setRequired(true))
].map(c => c.toJSON());

async function postPending() {
  const cfg = loadConfig();
  const channelId = cfg.requestChannelId || process.env.REQUEST_CHANNEL_ID;
  if (!channelId) return;
  let channel;
  try { channel = await client.channels.fetch(channelId); } catch { return; }
  if (!channel) return;

  try {
    const images = await api('GET', '/v1/discord/bot/pending-group-images');
    for (const img of (images || [])) {
      if (posted.has('gi_' + img.Id)) continue;
      const embed = new EmbedBuilder()
        .setTitle('Group logo request')
        .setDescription(`Group: ${img.GroupName} (${img.GroupId})\nKind: ${img.Kind}\nSize: ${img.Width}x${img.Height}\nUploader: ${img.Uploader} (${img.UploaderId})`)
        .setImage(WEBSITE + img.ImageUrl);
      const row = new ActionRowBuilder().addComponents(
        new ButtonBuilder().setCustomId('gi_approve_' + img.Id).setLabel('Accept').setStyle(ButtonStyle.Success),
        new ButtonBuilder().setCustomId('gi_reject_' + img.Id).setLabel('Deny').setStyle(ButtonStyle.Danger)
      );
      await channel.send({ embeds: [embed], components: [row] });
      posted.add('gi_' + img.Id);
    }
  } catch (e) { console.error('pending group images failed:', e.message); }

  try {
    const items = await api('GET', '/v1/discord/bot/pending-ugc');
    for (const u of (items || [])) {
      if (posted.has('ugc_' + u.Id)) continue;
      const embed = new EmbedBuilder()
        .setTitle('UGC publish request')
        .setDescription(`Name: ${u.Name}\nType: ${u.AssetType}\nMethod: ${u.Method}\nUploader: ${u.Uploader} (${u.UserId})\nFee: 250 Robux (refunded if denied)`);
      const row = new ActionRowBuilder().addComponents(
        new ButtonBuilder().setCustomId('ugc_approve_' + u.Id).setLabel('Accept').setStyle(ButtonStyle.Success),
        new ButtonBuilder().setCustomId('ugc_reject_' + u.Id).setLabel('Deny').setStyle(ButtonStyle.Danger)
      );
      await channel.send({ embeds: [embed], components: [row] });
      posted.add('ugc_' + u.Id);
    }
  } catch (e) { console.error('pending ugc failed:', e.message); }

  savePosted(posted);
}

client.once('ready', async () => {
  console.log('Bot ready as', client.user.tag);
  const rest = new REST({ version: '10' }).setToken(TOKEN);
  try {
    await rest.put(Routes.applicationCommands(client.user.id), { body: commands });
    console.log('Slash commands registered.');
  } catch (e) { console.error('Command registration failed:', e); }
  postPending();
  setInterval(postPending, 30000);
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

      const isAdmin = interaction.memberPermissions && interaction.memberPermissions.has('Administrator');
      if (!isAdmin) {
        await interaction.reply({ content: 'Only admins can decide requests.', ephemeral: true });
        return;
      }

      if (interaction.customId.startsWith('gi_approve_') || interaction.customId.startsWith('gi_reject_')) {
        const id = interaction.customId.split('_').pop();
        const decision = interaction.customId.startsWith('gi_approve_') ? 'approve' : 'reject';
        await interaction.deferUpdate();
        try {
          await api('POST', '/v1/discord/bot/group-image/decide', { Id: Number(id), Decision: decision });
          await interaction.editReply({ content: `Group logo request ${id}: ${decision}d.`, components: [] });
        } catch (e) {
          await interaction.followUp({ content: 'Failed: ' + e.message, ephemeral: true });
        }
        return;
      }

      if (interaction.customId.startsWith('ugc_approve_') || interaction.customId.startsWith('ugc_reject_')) {
        const id = interaction.customId.split('_').pop();
        const decision = interaction.customId.startsWith('ugc_approve_') ? 'approve' : 'reject';
        await interaction.deferUpdate();
        try {
          await api('POST', '/v1/discord/bot/ugc/decide', { Id: Number(id), Decision: decision, Reason: decision === 'reject' ? 'Rejected via Discord' : null });
          const msg = decision === 'reject'
            ? `UGC request ${id}: rejected. Submission fee refunded.`
            : `UGC request ${id}: approved.`;
          await interaction.editReply({ content: msg, components: [] });
        } catch (e) {
          await interaction.followUp({ content: 'Failed: ' + e.message, ephemeral: true });
        }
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