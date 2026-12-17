<?php
declare(strict_types=1);
require __DIR__ . '/common.php';

const MESSAGE_LIFETIME = 120;
const MAX_QUEUED = 8;
const MAX_BELLS = 10000;

$room = $_GET['room'] ?? '';
if (!preg_match('/^[0-9A-F]{32}$/D', $room)) reply(404);
$data = data_dir();
rate_limit($data);
$now = time();
$file = "$data/bell-$room.json";
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';
$fresh = function (array $bell) use ($now): array {
    $bell['queue'] = array_values(array_filter($bell['queue'] ?? [], fn($m) => $now - (int)$m[0] < MESSAGE_LIFETIME));
    return $bell;
};

if (($_GET['seen'] ?? '') !== '') {
    if ($method !== 'GET' || !file_exists($file)) reply(404);
    $bell = json_decode((string)@file_get_contents($file), true);
    if (!is_array($bell) || !isset($bell['seen'])) reply(404);
    reply(200, (string)max(0, $now - (int)$bell['seen']));
}

if ($method === 'PUT' || $method === 'POST') {
    $message = read_body();
    if (strpos($message, "\n") !== false) reply(400);
    if (!file_exists($file) && count(glob("$data/bell-*.json") ?: []) >= MAX_BELLS) reply(503);
    reply(with_locked_json($file, function ($bell) use ($fresh, $message, $now) {
        $bell = $fresh($bell ?? []);
        if (count($bell['queue']) >= MAX_QUEUED) return [$bell, 503];
        $bell['queue'][] = [$now, $message];
        return [$bell, 204];
    }));
}

if ($method !== 'GET') reply(405);
$messages = with_locked_json($file, function ($bell) use ($fresh, $now) {
    $bell = $fresh($bell ?? []);
    $messages = array_map(fn($m) => $m[1], $bell['queue']);
    $bell['queue'] = [];
    $bell['seen'] = $now;
    return [$bell, $messages];
});
reply(200, implode("\n", $messages));
